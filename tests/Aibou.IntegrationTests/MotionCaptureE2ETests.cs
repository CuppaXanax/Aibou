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
            [new CaptureAudioTrack("", "room", 0, new FrameRate(48000), 1, [0.2f, 0.4f])],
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
        Assert.Equal(2, restored.AudioTracks[0].SampleFrameCount);
        Assert.Equal(1, restored.Markers.Length);
    }
}
