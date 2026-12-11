using System.Numerics;
using System.Text;
using System.Text.Json;
using Aibou.Audio;
using Aibou.Audio.Web;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Levels;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Ui;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class AudioAndLevelUnitTests
{
    private sealed class MemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "Memory";

        public void Add(string uri, byte[] bytes) => _files[uri] = bytes;
        public void AddUtf8(string uri, string text) => _files[uri] = Encoding.UTF8.GetBytes(text);

        public bool CanHandle(string uri) => _files.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(uri, out byte[]? data))
                throw new FileNotFoundException($"Memory asset not found: {uri}");
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    private struct TagComponent
    {
        public int Code;
    }

    private sealed class TagComponentFactory : ILevelComponentFactory
    {
        public string TypeKey => "Tag";

        public void Apply(Entity entity, JsonElement data)
        {
            int code = data.TryGetProperty("code", out var prop) ? prop.GetInt32() : 0;
            entity.Set(new TagComponent { Code = code });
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
        SoundHandle sound = audio.LoadSound(wav);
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
    public void NullAudioDevice_SteadyStatePlay_AllocatesZeroBytes()
    {
        using var audio = new NullAudioDevice(maxVoices: 16);
        SoundHandle sound = audio.LoadSound(Wav16PcmDecoder.CreateSilentWav(44100, 1, 64));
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
        SoundHandle sound = audio.LoadSound(Wav16PcmDecoder.CreateSilentWav(44100, 2, 128));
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
        SoundHandle oneShot = audio.LoadSound(Wav16PcmDecoder.CreateSilentWav(44100, 1, 441));
        SoundHandle loopSound = audio.LoadSound(Wav16PcmDecoder.CreateSilentWav(44100, 1, 441));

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
    public async Task LevelLoader_LoadsJsonFromContentProvider_WiresHierarchyComponentsAndSignals()
    {
        const string levelJson = """
        {
          "version": 1,
          "name": "Chamber_Unit",
          "entities": [
            {
              "id": "root",
              "name": "ChamberRoot",
              "transform": { "position": [0, 0, 0] }
            },
            {
              "id": "btn_1",
              "name": "FloorButton",
              "parent": "root",
              "transform": { "position": [2, 0, 0] },
              "components": [
                { "type": "Tag", "data": { "code": 42 } }
              ]
            },
            {
              "id": "door_1",
              "name": "ExitDoor",
              "parent": "root",
              "transform": { "position": [0, 0, -5] }
            }
          ],
          "connections": [
            { "from": "btn_1", "output": "Pressed", "to": "door_1", "input": "Open", "delay": 0.0 }
          ]
        }
        """;

        var provider = new MemoryContentProvider();
        provider.AddUtf8("levels/chamber_unit.json", levelJson);

        using IAibouHost host = AibouHostBuilder.Create()
            .AddWorld()
            .Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var loader = new LevelLoader(provider)
            .RegisterComponentFactory(new TagComponentFactory());

        LevelInstance instance = await loader.LoadAsync(world, "levels/chamber_unit.json");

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
            if (atlas[i] == 255) { hasLitPixel = true; break; }
        }
        Assert.True(hasLitPixel);

        Assert.True(PrecompiledWgslShaderCompiler.TryGetWgslSource("AibouUiVS", out string wgsl));
        Assert.Contains("fn UiVS", wgsl, StringComparison.Ordinal);
        Assert.Contains("fn UiPS", wgsl, StringComparison.Ordinal);
    }
}
