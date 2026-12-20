using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Levels;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.UnitTests;
using Aibou.World;
using MemoryPack;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed partial class LevelAudioUiIntegrationTests
{
    private sealed class MemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "MemoryChamber";
        public void Add(string uri, byte[] bytes) => _assets[uri] = bytes;
        public bool CanHandle(string uri) => _assets.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_assets.TryGetValue(uri, out byte[]? bytes))
            {
                throw new FileNotFoundException($"Missing in-memory asset '{uri}'.");
            }

            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }

    [MemoryPackable]
    private partial struct DoorComponent
    {
        public float OpenHeight;
    }

    private sealed class DoorComponentFactory : ILevelComponentFactory
    {
        public string TypeKey => "Door";

        public void Apply(Entity entity, ReadOnlySpan<byte> payload)
        {
            DoorComponent door = payload.IsEmpty
                ? new DoorComponent { OpenHeight = 3.0f }
                : MemoryPackSerializer.Deserialize<DoorComponent>(payload);
            entity.Set(door);
        }
    }

    private static LevelDocument CreateSampleChamber() => new()
    {
        Version = 1,
        Name = "TestChamber01",
        Entities =
        [
            new LevelEntityDesc
            {
                Id = "floor",
                Name = "ChamberFloor",
                Transform = new LevelTransformDesc { Position = new Vector3(0, -1.0f, 0) },
                Model = "models/chamber_prop.glb",
                Collider = new LevelColliderDesc { Kind = "mesh", Motion = "static", Friction = 0.6f },
            },
            new LevelEntityDesc
            {
                Id = "button",
                Name = "WeightedButton",
                Transform = new LevelTransformDesc { Position = new Vector3(0, 0.2f, 0) },
                Collider = new LevelColliderDesc { Kind = "box", Extents = new Vector3(1.0f, 0.25f, 1.0f), Motion = "static", Sensor = true },
            },
            new LevelEntityDesc
            {
                Id = "cube",
                Name = "WeightedCube",
                Transform = new LevelTransformDesc { Position = new Vector3(0, 1.2f, 0) },
                Model = "models/chamber_prop.glb",
                Collider = new LevelColliderDesc { Kind = "box", Extents = new Vector3(0.4f), Motion = "dynamic", Mass = 5.0f },
            },
            new LevelEntityDesc
            {
                Id = "door",
                Name = "ChamberExitDoor",
                Transform = new LevelTransformDesc { Position = new Vector3(0, 1.5f, -6.0f) },
                Collider = new LevelColliderDesc { Kind = "box", Extents = new Vector3(1.0f, 1.5f, 0.2f), Motion = "kinematic" },
                Components = [LevelComponentDesc.Create("Door", new DoorComponent { OpenHeight = 3.5f })],
            },
        ],
        Connections =
        [
            new LevelConnectionDesc { From = "button", Output = "TriggerEnter", To = "door", Input = "Open", Delay = 0.0f },
        ],
    };
    [Fact]
    public async Task SampleChamber_ButtonToDoorSignalAnd100ReloadCycles_FlatNativeCountsAndBoundedHeap()
    {
        var provider = new MemoryContentProvider();
        provider.Add("levels/chamber01.aiboulvl", LevelLoader.Serialize(CreateSampleChamber()));
        provider.Add("models/chamber_prop.glb", SampleAssetGenerator.GeneratePbrGltf2Glb());

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddSingleton<IContentProvider>(provider)
            .AddStandard3DRenderer(o =>
            {
                o.Width = 64;
                o.Height = 64;
            })
            .AddWorld()
            .AddWorldRendering()
            .Build();

        host.Start();

        var world = host.Services.GetRequiredService<EntityWorld>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        using var physics = new JoltPhysicsWorld3D();
        world.UsePhysics3D(physics);

        var loader = new LevelLoader(provider, content)
            .AddModelFeature()
            .AddPhysicsFeatures()
            .RegisterComponentFactory(new DoorComponentFactory());

        // 1. Load chamber and verify cube dropping onto button triggers button -> door Open signal
        LevelInstance first = await loader.LoadAsync(world, "levels/chamber01.aiboulvl");
        Assert.Equal(4, first.EntityCount);
        Assert.Equal(4, physics.BodyCount);

        EntityId doorId = first.GetEntity("door");
        Assert.Equal(3.5f, world.Table<DoorComponent>().GetRef(doorId).OpenHeight);

        bool doorReceivedOpen = false;
        SignalId openSig = SignalId.From("Open");
        for (int frame = 1; frame <= 60; frame++)
        {
            host.Tick(1.0 / 60.0);
            var delivered = world.Signals.Delivered;
            for (int i = 0; i < delivered.Length; i++)
            {
                if (delivered[i].Target == doorId && delivered[i].Id == openSig)
                {
                    doorReceivedOpen = true;
                }
            }
            if (doorReceivedOpen)
            {
                break;
            }
        }
        Assert.True(doorReceivedOpen, "Expected weighted cube dropping onto button sensor to route TriggerEnter -> Open to door.");

        // 2. Warm up reload path, then measure 100 EntityWorld.Reset() + reload cycles
        await loader.ReloadAsync(world, "levels/chamber01.aiboulvl");
        host.Tick(1.0 / 60.0);

        int baselineBodies = physics.BodyCount;
        int baselineEntities = world.EntityCount;
        int baselineRenderInstances = renderer.Scene.ActiveInstanceCount;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long heapBefore = GC.GetTotalMemory(forceFullCollection: true);

        for (int cycle = 0; cycle < 100; cycle++)
        {
            await loader.ReloadAsync(world, "levels/chamber01.aiboulvl");
            host.Tick(1.0 / 60.0);
        }

        Assert.Equal(baselineBodies, physics.BodyCount);
        Assert.Equal(baselineEntities, world.EntityCount);
        Assert.Equal(baselineRenderInstances, renderer.Scene.ActiveInstanceCount);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long heapAfter = GC.GetTotalMemory(forceFullCollection: true);
        long heapGrowthBytes = heapAfter - heapBefore;
        Assert.True(
            heapGrowthBytes < 1024 * 1024,
            $"Expected managed heap growth < 1 MB over 100 level reloads, but grew by {heapGrowthBytes:N0} bytes.");
    }

    [Fact]
    public void XAudio2AudioDevice_SilentSmokeTest_PlaysOrSkipsCleanlyWithoutAudioEndpoint()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWindowsAudio(maxVoices: 8)
            .Build();

        host.Start();

        var audio = host.Services.GetRequiredService<XAudio2AudioDevice>();
        // Strictly zero-amplitude PCM so this test is completely silent even on machines with active speakers.
        byte[] silentWav = Wav16PcmDecoder.CreateSilentWav(sampleRate: 44100, channels: 1, sampleFrames: 2048);
        SoundHandle sound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(silentWav));
        Assert.True(sound.IsValid);

        audio.MasterVolume = 0.0f;
        audio.SetListener(Vector3.Zero, Quaternion.Identity);

        var playParams = new AudioPlayParams(Volume: 0.0f, Pitch: 1.0f, Loop: false, Spatial: true, Position: new Vector3(1, 0, -2));
        VoiceHandle voice = audio.Play(sound, in playParams);
        Assert.True(voice.IsValid);

        audio.SetVoicePosition(voice, new Vector3(2, 0, -2));
        host.Tick(1.0 / 60.0);
        audio.Stop(voice);
        Assert.Equal(0, audio.ActiveVoiceCount);
    }

    [Fact]
    public void UiOverlayPass_D3D12Readback_RendersSolidRectCrosshairAndBitmapFontText()
    {
        const uint W = 128;
        const uint H = 128;

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = W;
                o.InitialHeight = H;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = W;
                o.Height = H;
            })
            .AddUiOverlay()
            .Build();

        host.Start();

        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var ui = host.Services.GetRequiredService<UiOverlayPass>();

        // Queue solid green rect (top-left), bright red crosshair at center, and white bitmap text
        ui.DpiScale = 1.0f;
        ui.DrawRect(new Vector2(8, 8), new Vector2(24, 24), new Color4(0.0f, 1.0f, 0.0f, 1.0f));
        ui.DrawRect(new Vector2(60, 62), new Vector2(8, 4), new Color4(1.0f, 0.0f, 0.0f, 1.0f));
        ui.DrawText(new Vector2(8, 48), "HI".AsSpan(), new Color4(1.0f, 1.0f, 1.0f, 1.0f), scale: 2.0f);

        host.Tick(1.0 / 60.0);
        rhi.WaitIdle();

        Assert.True(ui.QuadsDrawnLastFrame >= 4);

        byte[] rgba = new byte[W * H * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint rw, out uint rh));
        Assert.Equal(W, rw);
        Assert.Equal(H, rh);

        // Check green rect interior pixel (20, 20)
        int greenIdx = (int)((20 * W + 20) * 4);
        Assert.True(rgba[greenIdx + 1] > 200 && rgba[greenIdx + 0] < 40,
            $"Expected bright green UI rect at (20,20), got RGBA=({rgba[greenIdx]},{rgba[greenIdx + 1]},{rgba[greenIdx + 2]},{rgba[greenIdx + 3]})");

        // Check red crosshair pixel (64, 64)
        int redIdx = (int)((64 * W + 64) * 4);
        Assert.True(rgba[redIdx + 0] > 200 && rgba[redIdx + 1] < 40,
            $"Expected bright red crosshair at (64,64), got RGBA=({rgba[redIdx]},{rgba[redIdx + 1]},{rgba[redIdx + 2]},{rgba[redIdx + 3]})");

        // Check white bitmap font glyph pixels inside the "HI" bounding box [8..40, 48..64]
        int brightTextPixels = 0;
        for (int y = 48; y < 64; y++)
        {
            for (int x = 8; x < 40; x++)
            {
                int idx = (int)((y * W + x) * 4);
                if (rgba[idx + 0] > 200 && rgba[idx + 1] > 200 && rgba[idx + 2] > 200)
                {
                    brightTextPixels++;
                }
            }
        }
        Assert.True(brightTextPixels >= 20, $"Expected visible white bitmap font pixels for 'HI', found {brightTextPixels}.");
    }

    [Fact]
    public void UiOverlayPass_SteadyStateTextViaTryFormatOnStackSpan_AllocatesZeroBytes()
    {
        const uint W = 64;
        const uint H = 64;

        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = W;
                o.InitialHeight = H;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = W;
                o.Height = H;
                var capacity = typeof(RendererOptions).GetProperty("MaxUiQuadsPerFrame");
                Assert.NotNull(capacity);
                capacity.SetValue(o, 12);
            })
            .AddUiOverlay()
            .Build();

        host.Start();

        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        ui.DrawText(Vector2.Zero, "123456789012345", Color4.White);
        Assert.Equal(12, ui.QueuedQuadCount);
        host.RunFrames(1);
        Assert.Equal(12, ui.QuadsDrawnLastFrame);
        Assert.Equal(3, ui.DroppedQuadsLastFrame);
        host.RunFrames(1);
        Assert.Equal(0, ui.DroppedQuadsLastFrame);
        int frameCounter = 0;

        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            frameCounter++;
            Span<char> hudBuffer = stackalloc char[64];
            "FPS: ".AsSpan().CopyTo(hudBuffer);
            frameCounter.TryFormat(hudBuffer[5..], out int written);

            ui.DrawRect(new Vector2(30, 31), new Vector2(4, 2), Color4.White);
            ui.DrawText(new Vector2(4, 4), hudBuffer[..(5 + written)], Color4.White, 1.0f);

            host.Tick(1.0 / 60.0);
        });
    }
}
