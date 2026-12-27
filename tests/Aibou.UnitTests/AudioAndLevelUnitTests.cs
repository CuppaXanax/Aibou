using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.WebAudio;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Levels;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.UI;
using Aibou.Rhi.WebGpu;
using Aibou.World;
using MemoryPack;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed partial class AudioAndLevelUnitTests
{
    private sealed class MemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "Memory";

        public void Add(string uri, byte[] bytes) => _files[uri] = bytes;

        public bool CanHandle(string uri) => _files.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(uri, out byte[]? data))
            {
                throw new FileNotFoundException($"Memory asset not found: {uri}");
            }

            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    [MemoryPackable]
    private partial struct TagComponent
    {
        public int Code;
    }

    private sealed class TagComponentFactory : ILevelComponentFactory
    {
        public string TypeKey => "Tag";

        public void Apply(Entity entity, ReadOnlySpan<byte> payload)
        {
            entity.Set(MemoryPackSerializer.Deserialize<TagComponent>(payload));
        }
    }

    [Fact]
    public void Wav16PcmDecoder_ParsesMonoAndStereoAndConvertsToFloat32()
    {
        byte[] monoWav = Wav16PcmDecoder.CreateSilentWav(sampleRate: 44100, channels: 1, sampleFrames: 256);
        // Write a known non-zero sample (+16384 => +0.5f) at frame 0
        monoWav[44] = 0x00;
        monoWav[45] = 0x40;

        Wav16PcmData decoded = Wav16PcmDecoder.Decode(monoWav);
        Assert.Equal(44100, decoded.SampleRate);
        Assert.Equal(1, decoded.Channels);
        Assert.Equal(256, decoded.SampleFrameCount);

        float[] floats = decoded.ToInterleavedFloat32();
        Assert.Equal(256, floats.Length);
        Assert.InRange(floats[0], 0.499f, 0.501f);
        Assert.Equal(0f, floats[1]);

        byte[] stereoWav = Wav16PcmDecoder.CreateSilentWav(sampleRate: 48000, channels: 2, sampleFrames: 128);
        Wav16PcmData stereo = Wav16PcmDecoder.Decode(stereoWav);
        Assert.Equal(48000, stereo.SampleRate);
        Assert.Equal(2, stereo.Channels);
        Assert.Equal(128, stereo.SampleFrameCount);

        Assert.Throws<InvalidDataException>(() => Wav16PcmDecoder.Decode(new byte[16]));
    }

    [Fact]
    public void NullAudioDevice_FixedVoicePool_StealsOldestAndTracksPositions()
    {
        using var audio = new NullAudioDevice(maxVoices: 4);
        byte[] wav = Wav16PcmDecoder.CreateSilentWav(44100, 1, 64);
        SoundHandle sound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(wav));
        Assert.True(sound.IsValid);
        Assert.Equal(1, audio.LoadedSoundCount);

        var p = new AudioPlayParams(Volume: 0.8f, Pitch: 1.0f, Spatial: true, Position: new Vector3(1, 2, 3));
        VoiceHandle v0 = audio.Play(sound, in p);
        VoiceHandle v1 = audio.Play(sound, in p);
        VoiceHandle v2 = audio.Play(sound, in p);
        VoiceHandle v3 = audio.Play(sound, in p);

        Assert.Equal(4, audio.ActiveVoiceCount);
        Assert.Equal(0, audio.StolenVoiceCount);
        Assert.True(audio.IsVoiceActive(v0));

        // 5th Play must steal v0 (oldest)
        VoiceHandle v4 = audio.Play(sound, in p);
        Assert.Equal(4, audio.ActiveVoiceCount);
        Assert.Equal(1, audio.StolenVoiceCount);
        Assert.False(audio.IsVoiceActive(v0));
        Assert.True(audio.IsVoiceActive(v1));
        Assert.True(audio.IsVoiceActive(v4));

        // Listener & voice position updates
        audio.SetListener(new Vector3(5, 6, 7), Quaternion.Identity);
        Assert.Equal(new Vector3(5, 6, 7), audio.ListenerPosition);

        audio.SetVoicePosition(v4, new Vector3(10, 0, -4));
        Assert.True(audio.TryGetVoicePosition(v4, out Vector3 v4Pos));
        Assert.Equal(new Vector3(10, 0, -4), v4Pos);

        audio.Stop(v4);
        Assert.False(audio.IsVoiceActive(v4));
        Assert.Equal(3, audio.ActiveVoiceCount);
    }

    [Fact]
    public void NullAudioDevice_UnloadSoundStopsVoicesAndRejectsRepeatedUnload()
    {
        using var audio = new NullAudioDevice(maxVoices: 4);
        SoundHandle sound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(
            Wav16PcmDecoder.CreateSilentWav(48000, 1, 128)));
        VoiceHandle voice = audio.Play(sound, new AudioPlayParams(Loop: true));

        Assert.True(audio.IsVoiceActive(voice));
        Assert.True(audio.UnloadSound(sound));
        Assert.False(audio.IsVoiceActive(voice));
        Assert.Equal(0, audio.LoadedSoundCount);
        Assert.False(audio.UnloadSound(sound));
    }

    [Fact]
    public void NullAudioDevice_SteadyStatePlay_AllocatesZeroBytes()
    {
        using var audio = new NullAudioDevice(maxVoices: 16);
        SoundHandle sound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(44100, 1, 64)));
        var playParams = new AudioPlayParams(Volume: 0.5f, Pitch: 1.0f, Spatial: true, Position: new Vector3(2, 1, 0));

        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            VoiceHandle v = audio.Play(sound, in playParams);
            audio.SetVoicePosition(v, new Vector3(3, 1, 0));
            audio.SetListener(Vector3.Zero, Quaternion.Identity);
            audio.Stop(v);
        });
    }

    [Fact]
    public void WebAudioDevice_WithNullBridge_LoadsWavAndPlaysZeroAlloc()
    {
        using var audio = new WebAudioDevice(new NullWebAudioBridge(), maxVoices: 8);
        SoundHandle sound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(44100, 2, 128)));
        Assert.True(sound.IsValid);

        var playParams = new AudioPlayParams(Volume: 1.0f, Pitch: 1.0f, Spatial: true, Position: new Vector3(1, 0, 2));
        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            VoiceHandle v = audio.Play(sound, in playParams);
            audio.SetVoicePosition(v, new Vector3(2, 0, 2));
            audio.SetListener(Vector3.Zero, Quaternion.Identity);
            audio.Stop(v);
        });
    }

    [Fact]
    public void WebAudioDevice_ReleasesFinishedOneShotsInTick_PreservingLoopingVoices()
    {
        using var audio = new WebAudioDevice(new NullWebAudioBridge(), maxVoices: 8);
        using var host = AibouHostBuilder.Create()
            .AddSubsystem(_ => audio)
            .Build();
        host.Start();

        // 441 samples @ 44100 Hz = 0.01 seconds
        SoundHandle oneShot = audio.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(44100, 1, 441)));
        SoundHandle loopSound = audio.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(44100, 1, 441)));

        var loopParams = new AudioPlayParams(Volume: 0.8f, Pitch: 1.0f, Loop: true);
        var shotParams = new AudioPlayParams(Volume: 1.0f, Pitch: 1.0f, Loop: false);

        VoiceHandle ambientLoop = audio.Play(loopSound, in loopParams);
        Assert.True(audio.IsVoiceActive(ambientLoop));

        for (int i = 0; i < 40; i++)
        {
            audio.Play(oneShot, in shotParams);
            host.RunFrames(2, fixedDeltaTimeSeconds: 0.01);
        }

        Assert.True(audio.IsVoiceActive(ambientLoop));
        Assert.Equal(1, audio.ActiveVoiceCount);
    }

    [Fact]
    public async Task LevelLoader_LoadsMemoryPackFromContentProvider_WiresHierarchyComponentsAndSignals()
    {
        var document = new LevelDocument
        {
            Version = 1,
            Name = "Chamber_Unit",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "root",
                    Name = "ChamberRoot",
                    Transform = new LevelTransformDesc { Position = Vector3.Zero },
                },
                new LevelEntityDesc
                {
                    Id = "btn_1",
                    Name = "FloorButton",
                    Parent = "root",
                    Transform = new LevelTransformDesc
                    {
                        Position = new Vector3(2, 0, 0),
                        Rotation = Quaternion.CreateFromYawPitchRoll(0.5f, 0f, 0f),
                        Scale = new Vector3(1, 2, 3),
                    },
                    Components = [LevelComponentDesc.Create("Tag", new TagComponent { Code = 42 })],
                },
                new LevelEntityDesc
                {
                    Id = "door_1",
                    Name = "ExitDoor",
                    Parent = "root",
                    Transform = new LevelTransformDesc { Position = new Vector3(0, 0, -5) },
                    Collider = new LevelColliderDesc { Kind = "box", Extents = new Vector3(1f, 1.5f, 0.2f), Motion = "kinematic" },
                },
            ],
            Connections =
            [
                new LevelConnectionDesc { From = "btn_1", Output = "Pressed", To = "door_1", Input = "Open", Delay = 0.0f },
            ],
        };

        byte[] levelBytes = LevelLoader.Serialize(document);

        // Binary round-trip preserves blittable vectors, quaternions, collider data, and component payloads.
        LevelDocument roundTrip = LevelLoader.Deserialize(levelBytes);
        Assert.Equal("Chamber_Unit", roundTrip.Name);
        Assert.Equal(3, roundTrip.Entities.Length);
        LevelTransformDesc btnTransform = roundTrip.Entities[1].Transform!;
        Assert.Equal(new Vector3(2, 0, 0), btnTransform.Position);
        Assert.Equal(Quaternion.CreateFromYawPitchRoll(0.5f, 0f, 0f), btnTransform.Rotation);
        Assert.Equal(new Vector3(1, 2, 3), btnTransform.Scale);
        Assert.Equal(new Vector3(1f, 1.5f, 0.2f), roundTrip.Entities[2].Collider!.Extents);
        Assert.Equal("kinematic", roundTrip.Entities[2].Collider!.Motion);
        Assert.Equal("Tag", roundTrip.Entities[1].Components![0].Type);
        Assert.Equal(42, MemoryPackSerializer.Deserialize<TagComponent>(roundTrip.Entities[1].Components![0].Payload).Code);
        Assert.Equal("Open", roundTrip.Connections[0].Input);
        Assert.Throws<InvalidDataException>(() => LevelLoader.Deserialize(ReadOnlySpan<byte>.Empty));

        // Strip the collider for this physics-free world before loading through the content provider.
        document.Entities[2].Collider = null;
        var provider = new MemoryContentProvider();
        provider.Add("levels/chamber_unit.aiboulvl", LevelLoader.Serialize(document));
        using IAibouHost host = AibouHostBuilder.Create()
            .AddWorld()
            .Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var loader = new LevelLoader(provider)
            .RegisterComponentFactory(new TagComponentFactory());

        LevelInstance instance = await loader.LoadAsync(world, "levels/chamber_unit.aiboulvl");

        Assert.Equal("Chamber_Unit", instance.Name);
        Assert.Equal(3, instance.EntityCount);
        Assert.Equal(1, instance.ConnectionCount);

        EntityId btnId = instance.GetEntity("btn_1");
        EntityId doorId = instance.GetEntity("door_1");
        Assert.True(world.IsAlive(btnId));
        Assert.True(world.IsAlive(doorId));
        Assert.Equal(42, world.Table<TagComponent>().GetRef(btnId).Code);

        // Emit button output -> delivered to door on next frame tick
        world.Signals.Emit(new Signal(btnId, EntityId.Invalid, SignalId.From("Pressed"), 1.0f));
        host.Tick(0.016);

        Assert.Equal(1, world.Signals.Delivered.Length);
        Assert.Equal(doorId, world.Signals.Delivered[0].Target);
        Assert.Equal(SignalId.From("Open"), world.Signals.Delivered[0].Id);
    }

    [Fact]
    public void UiOverlayAssets_BitmapFontAndPrecompiledWgslAreAvailable()
    {
        byte[] atlas = BitmapFont8x8.BuildAtlasRgba();
        Assert.Equal((int)(BitmapFont8x8.AtlasWidth * BitmapFont8x8.AtlasHeight * 4), atlas.Length);

        bool hasLitPixel = false;
        for (int i = 3; i < atlas.Length; i += 4)
        {
            if (atlas[i] == 255)
            {
                hasLitPixel = true;
                break;
            }
        }
        Assert.True(hasLitPixel);

        var requests = UiOverlayShaders.Requests(Aibou.Rhi.RhiShaderTarget.Wgsl);
        Assert.Contains("fn UiVS", requests[0].Source, StringComparison.Ordinal);
        Assert.Contains("fn UiPS", requests[1].Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LevelLoader_DiffableJsonAuthoringFormat_RoundTripsAndLoadsDirectly()
    {
        var doc = new LevelDocument
        {
            Version = 1,
            Name = "ArenaDiffable",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "spawn_01",
                    Name = "PlayerSpawn",
                    Transform = new LevelTransformDesc
                    {
                        Position = new Vector3(12.5f, 1f, -4.25f),
                        Rotation = Quaternion.Identity,
                        Scale = new Vector3(1f, 2f, 1f),
                    },
                    Collider = new LevelColliderDesc
                    {
                        Kind = "box",
                        Extents = new Vector3(0.5f, 1f, 0.5f),
                        Motion = "static",
                    },
                    Components =
                    [
                        new LevelComponentDesc
                        {
                            Type = "team_spawn",
                            JsonPayload = "{\"team\":1,\"priority\":5}",
                        },
                    ],
                },
            ],
            Connections =
            [
                new LevelConnectionDesc
                {
                    From = "spawn_01",
                    Output = "OnEntered",
                    To = "spawn_01",
                    Input = "Trigger",
                    Delay = 0.25f,
                },
            ],
        };

        string json = LevelLoader.SerializeJson(doc);
        Assert.Contains("\"name\": \"ArenaDiffable\"", json, StringComparison.Ordinal);
        Assert.Contains("\"position\": [", json, StringComparison.Ordinal);
        Assert.Contains("\"jsonPayload\":", json, StringComparison.Ordinal);

        // Verify JSON comments & trailing commas are accepted for human authoring.
        string commentedJson = "// Authoring level comment\n" + json.Replace("\"version\": 1,", "\"version\": 1, /* schema */", StringComparison.Ordinal);
        LevelDocument parsed = LevelLoader.DeserializeJson(commentedJson);
        Assert.Equal("ArenaDiffable", parsed.Name);
        Assert.Single(parsed.Entities);
        Assert.Equal(new Vector3(12.5f, 1f, -4.25f), parsed.Entities[0].Transform!.Position);
        Assert.Equal("{\"team\":1,\"priority\":5}", parsed.Entities[0].Components![0].JsonPayload);

        // Verify LevelLoader.LoadFromBytesAsync auto-detects UTF-8 JSON bytes directly (with comments).
        doc.Entities[0].Collider = null;
        doc.Entities[0].Components = null;
        string loadableJson = "// Authoring level comment\n" + LevelLoader.SerializeJson(doc);
        using var world = new EntityWorld(maxEntities: 64);
        var loader = new LevelLoader(new FileSystemContentProvider(Path.GetTempPath()));
        LevelInstance instance = await loader.LoadFromBytesAsync(world, System.Text.Encoding.UTF8.GetBytes(loadableJson));
        Assert.Equal("ArenaDiffable", instance.Name);
        Assert.Equal(1, instance.EntityCount);
        Assert.True(instance.TryGetEntity("spawn_01", out EntityId id));
        Assert.Equal(new Vector3(12.5f, 1f, -4.25f), world.Transforms.Positions[id.SlotIndex]);
    }

    [Fact]
    public async Task AssetCookingPipeline_LevelCooker_IncrementalCookMatchesRuntimeLoad()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "aibou-cook-test-" + Guid.NewGuid().ToString("N"));
        string srcDir = Path.Combine(tempRoot, "src");
        string outDir = Path.Combine(tempRoot, "cooked");
        Directory.CreateDirectory(Path.Combine(srcDir, "levels"));

        try
        {
            var doc = new LevelDocument
            {
                Version = 1,
                Name = "CookedArena",
                Entities =
                [
                    new LevelEntityDesc
                    {
                        Id = "pillar_01",
                        Transform = new LevelTransformDesc { Position = new Vector3(3f, 4f, 5f) },
                    },
                ],
            };

            string authoringPath = Path.Combine(srcDir, "levels", "arena.aiboulvl.json");
            await File.WriteAllTextAsync(authoringPath, LevelLoader.SerializeJson(doc));

            var pipeline = new Aibou.Content.Cooking.AssetCookingPipeline()
                .Register(new LevelCooker());

            IReadOnlyList<Aibou.Content.Cooking.AssetCookResult> firstPass =
                await pipeline.CookDirectoryAsync(srcDir, outDir, targetPlatform: "windows");
            Assert.Single(firstPass);
            Assert.False(firstPass[0].UpToDate);
            Assert.Equal("levels/arena.aiboulvl.json", firstPass[0].SourceRelativePath);
            Assert.Equal("levels/arena.aiboulvl", firstPass[0].OutputRelativePath);
            Assert.True(firstPass[0].CookedBytes < firstPass[0].SourceBytes);

            // The pipeline always invokes cookers; content-hash reuse is owned by Aibou.Cooker (ContentCooker).
            IReadOnlyList<Aibou.Content.Cooking.AssetCookResult> secondPass =
                await pipeline.CookDirectoryAsync(srcDir, outDir, targetPlatform: "windows");
            Assert.Single(secondPass);
            Assert.False(secondPass[0].UpToDate);

            IReadOnlyList<Aibou.Content.Cooking.AssetCookResult> forcedPass =
                await pipeline.CookDirectoryAsync(srcDir, outDir, targetPlatform: "windows", forceRebuild: true);
            Assert.Single(forcedPass);
            Assert.False(forcedPass[0].UpToDate);

            // Cooked .aiboulvl loads cleanly via LevelLoader.
            using var world = new EntityWorld(maxEntities: 64);
            var loader = new LevelLoader(new FileSystemContentProvider(outDir));
            LevelInstance instance = await loader.LoadAsync(world, "levels/arena.aiboulvl");
            Assert.Equal("CookedArena", instance.Name);
            Assert.Equal(new Vector3(3f, 4f, 5f), world.Transforms.Positions[instance.GetEntity("pillar_01").SlotIndex]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void AssetTypeRegistry_LongestSuffixFirst_BeatsRegistrationOrderAndSupportsCustomTypes()
    {
        // Register generic ".json" BEFORE compound suffixes to prove longest-suffix-first precedence.
        var registry = new AssetTypeRegistry()
            .Register(new AssetTypeDescriptor("material", Aibou.Core.Reload.AssetKind.Material, [".json", ".aiboumat"]))
            .Register(new AssetTypeDescriptor("level", Aibou.Core.Reload.AssetKind.Level, [".aiboulvl.json", ".aiboulvl"], ".aiboulvl"))
            .Register(new AssetTypeDescriptor("quest", Aibou.Core.Reload.AssetKind.Level, [".quest.json"]));

        Assert.True(registry.TryResolve("levels/arena.aiboulvl.json", out AssetTypeDescriptor? levelDesc));
        Assert.Equal("level", levelDesc!.TypeKey);
        Assert.Equal(Aibou.Core.Reload.AssetKind.Level, levelDesc.Kind);
        Assert.Equal(".aiboulvl", levelDesc.CookedExtension);

        Assert.True(registry.TryResolve("data/intro.quest.json", out AssetTypeDescriptor? questDesc));
        Assert.Equal("quest", questDesc!.TypeKey);

        Assert.Equal(Aibou.Core.Reload.AssetKind.Material, registry.InferAssetKind("materials/metal.json"));
        Assert.Equal(Aibou.Core.Reload.AssetKind.Level, AssetTypeRegistry.Default.InferAssetKind("levels/test.AIBOULVL.JSON"));
        Assert.Equal(Aibou.Core.Reload.AssetKind.None, registry.InferAssetKind("readme.md"));
    }
}
