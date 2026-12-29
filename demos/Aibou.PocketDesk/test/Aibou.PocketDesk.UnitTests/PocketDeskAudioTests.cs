using System.Numerics;
using Aibou.Audio.WebAudio;
using Aibou.RHI.Shaders.Graph;
using Aibou.RHI.WebGpu;
using PocketDesk;
using Xunit;

namespace Aibou.PocketDesk.UnitTests;

public sealed class PocketDeskAudioTests
{
    [Fact]
    public void WebPcmStream_AcceptsCompleteFramesWithinCapacityAndResets()
    {
        var bridge = new RecordingWebAudioBridge();
        using var device = new WebAudioDevice(bridge);
        using var stream = device.CreatePcmStream(44100, 2, 8);
        stream.Volume = .75f;
        Assert.Equal(.75f, bridge.PcmVolume);
        float[] first = [0.25f, -0.25f, 0.5f, -0.5f, 0.75f, -0.75f];
        Assert.Equal(6, stream.SubmitSamples(first));
        Assert.Equal(6, stream.QueuedSamples);
        Assert.Equal(2, stream.SubmitSamples(new short[] { 10, 20, 30, 40 }));
        Assert.Equal(8, stream.QueuedSamples);
        Assert.Equal(new[] { 0.25f, -0.25f, 0.5f, -0.5f, 0.75f, -0.75f, 10f / 32768, 20f / 32768 }, bridge.Submitted);

        stream.Reset();
        Assert.Equal(0, stream.QueuedSamples);
        Assert.Equal(4, stream.SubmitSamples(new short[] { 10, 20, 30, 40 }));
    }

    [Fact]
    public void PureCartPhysics_BouncesAndSettlesOnTable()
    {
        using var physics = new CartPhysics([new(0, 4, 0)]);
        physics.Step(.2f);
        physics.Step(.15f);
        float contactHeight = physics.Pose(0).Translation.Y;
        physics.Step(.05f);
        Assert.True(physics.Pose(0).Translation.Y > contactHeight + .01f);

        for (int i = 0; i < 180; i++)
        {
            physics.Step(1f / 60f);
        }
        float settledHeight = physics.Pose(0).Translation.Y;
        Matrix4x4 settledPose = physics.Pose(0);
        float tableHeight = 2.85f * MathF.Abs(settledPose.M12) +
            .325f * MathF.Abs(settledPose.M22) +
            3.2f * MathF.Abs(settledPose.M32);
        Assert.InRange(MathF.Abs(settledHeight - tableHeight), 0f, .001f);
        for (int i = 0; i < 60; i++)
        {
            physics.Step(1f / 60f);
        }
        Assert.InRange(MathF.Abs(physics.Pose(0).Translation.Y - settledHeight), 0f, .001f);
    }

    [Fact]
    public void PocketDeskTypedMaterialGraphs_CompileToWgsl()
    {
        foreach (var graph in new[] { Lcd.Graph().Build(), Finishes.Oak().Build() })
        {
            ShaderGraphCompilation result = ShaderGraphCompiler.Compile(graph, new WgslGraphEmitter());
            Assert.False(string.IsNullOrWhiteSpace(result.Wgsl));
            Assert.Contains("fn EvaluateSurface", result.Wgsl, StringComparison.Ordinal);
        }
    }

    private sealed class RecordingWebAudioBridge : IWebAudioBridge
    {
        public readonly List<float> Submitted = [];
        private int _queued;
        private int _capacity;
        public float PcmVolume { get; private set; } = 1f;

        public void InitAudio() { }
        public void LoadSound(int soundId, int sampleRate, int channels, float[] interleavedFloat32) { }
        public void UnloadSound(int soundId) { }
        public void PlayVoice(int slot, int soundId, float volume, float pitch, bool loop, bool spatial, float x, float y, float z, float minDistance, float maxDistance, float pan = 0) { }
        public void StopVoice(int slot) { }
        public void SetVoicePosition(int slot, float x, float y, float z) { }
        public void SetListener(float px, float py, float pz, float fx, float fy, float fz, float ux, float uy, float uz) { }
        public void SetMasterVolume(float volume) { }
        public void ShutdownAudio() { }

        public int CreatePcmStream(int sampleRate, int channels, int bufferSamples)
        {
            _capacity = bufferSamples;
            return 1;
        }

        public int SubmitPcmStream(int streamId, float[] interleavedFloat32)
        {
            int accepted = Math.Min(interleavedFloat32.Length, _capacity - _queued);
            Submitted.AddRange(interleavedFloat32.AsSpan(0, accepted).ToArray());
            _queued += accepted;
            return accepted;
        }

        public int GetPcmStreamQueuedSamples(int streamId) => _queued;
        public void SetPcmStreamVolume(int streamId, float volume) => PcmVolume = volume;
        public void ResetPcmStream(int streamId) => _queued = 0;
        public void DestroyPcmStream(int streamId) => _queued = 0;
    }
}
