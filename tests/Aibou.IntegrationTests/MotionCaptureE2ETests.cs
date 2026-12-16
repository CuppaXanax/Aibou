using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class MotionCaptureE2ETests
{
    [Fact]
    public void StereoDialogueWindowsStayAlignedAcrossFractionalCutsAndSeeks()
    {
        var rate = new FrameRate(30000, 1001);
        var audio = new CaptureAudioTrack("speaker", "mic", 1, new FrameRate(48000), 2,
            [.1f, .2f, .3f, .4f, .5f, .6f]);
        var take = new MotionCaptureTake(rate, ["speaker"], [], [], [], [audio], [], []);
        var replay = new MotionCaptureAudioReplay(take, "speaker");
        float[] window = new float[8];
        Array.Fill(window, -1f);
        Assert.Equal(2, replay.CopyWindow(0, 1599, window));
        Assert.Equal(new float[] { 0, 0, 0, 0, .1f, .2f, .3f, .4f }, window);
        Assert.Equal(1, replay.CopyWindow(0, 1603, window));
        Assert.Equal(new float[] { .5f, .6f, 0, 0, 0, 0, 0, 0 }, window);
        Assert.Equal(0, replay.CopyWindow(0, long.MinValue, window));
        Assert.Equal(new float[8], window);
        Assert.Throws<ArgumentException>(() => replay.CopyWindow(0, 1601, window.AsSpan(1)));
    }

    [Fact]
    public void PortableTakeCanBeReplayedForMultipleActorsWithoutCaptureProviders()
    {
        CaptureBonePose[] bones =
        [
            CaptureBonePose.Create("Hips", new Vector3(0f, 1f, 0f), Quaternion.Identity, Vector3.One)
        ];
        MotionCaptureFrame[] frames =
        [
            new MotionCaptureFrame("Seed-san", "vmc-a", 0, 0, 0, Vector3.Zero, Quaternion.Identity, bones),
            new MotionCaptureFrame("Seed-san", "vmc-a", 10, 0, 1, new Vector3(2f, 0f, 0f), Quaternion.Identity, bones),
            new MotionCaptureFrame("Seed-san-partner-stream", "vmc-b", 0, 1, 0, Vector3.UnitX, Quaternion.Identity, bones),
            new MotionCaptureFrame("Seed-san-partner-stream", "vmc-b", 10, 1, 1, Vector3.UnitX * 3f, Quaternion.Identity, bones)
        ];
        var take = new MotionCaptureTake(
            new FrameRate(30),
            ["Seed-san", "Seed-san-partner-stream"],
            [new CaptureClockMapping("vmc-a", 0, new FrameRate(120), 0), new CaptureClockMapping("vmc-b", 40, new FrameRate(60), 0)],
            [new CaptureActorCalibration("Seed-san", Vector3.Zero, Quaternion.Identity, 1f)],
            frames,
            [
                new CaptureAudioTrack("Seed-san", "dialogue-a", 0, new FrameRate(30), 1, [0.1f, 0.2f, 0.3f, 0.4f]),
                new CaptureAudioTrack("Seed-san-partner-stream", "dialogue-b", 0, new FrameRate(30), 1, [0.7f, 0.8f, 0.9f, 1f])
            ],
            [CaptureMarker.Create(5, "cue", "middle")],
            [CaptureGap.Create("vmc-b", 11, 14)]);

        using var stream = new MemoryStream();
        MotionCaptureTakeCodec.Write(stream, take);
        stream.Position = 0;
        MotionCaptureTake restored = MotionCaptureTakeCodec.Read(stream);
        var skeleton = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "Hips", ParentIndex = -1, RestLocalTransform = new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One) }
            ]
        };
        var seedSanReplay = new MotionCaptureReplay(restored, "Seed-san", skeleton);
        var otherActorReplay = new MotionCaptureReplay(restored, "Seed-san-partner-stream", skeleton);
        var pose = new SkeletonPose(skeleton);
        seedSanReplay.Evaluate(5, pose);
        Assert.Equal(1f, seedSanReplay.RootPosition.X);
        otherActorReplay.Evaluate(5, pose);
        Assert.Equal(2f, otherActorReplay.RootPosition.X);
        Assert.Equal(4, restored.AudioTracks[0].SampleFrameCount);
        Assert.Equal(1, restored.Markers.Length);

        var seedSanAudio = new MotionCaptureAudioReplay(restored, "Seed-san");
        var partnerAudio = new MotionCaptureAudioReplay(restored, "Seed-san-partner-stream");
        float[] seedSanSamples = new float[2];
        float[] partnerSamples = new float[2];
        Assert.Equal(1, seedSanAudio.TrackCount);
        Assert.Equal(1, partnerAudio.TrackCount);
        Assert.True(seedSanAudio.CopyAt(0, 1, seedSanSamples, out int seedSanCopied));
        Assert.True(partnerAudio.CopyAt(0, 1, partnerSamples, out int partnerCopied));
        Assert.Equal(2, seedSanCopied);
        Assert.Equal(2, partnerCopied);
        Assert.Equal(new float[] { 0.2f, 0.3f }, seedSanSamples);
        Assert.Equal(new float[] { 0.8f, 0.9f }, partnerSamples);
    }
}
