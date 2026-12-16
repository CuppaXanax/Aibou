using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Time;

namespace Aibou;

internal sealed class CapturePlaybackProbe
{
    private readonly MotionCaptureReplay _replay;
    private readonly SkeletonPose _pose;

    public CapturePlaybackProbe()
    {
        var rate = new FrameRate(120);
        var take = new MotionCaptureTake(rate, ["speaker"], [new CaptureClockMapping("pose", 0, rate, 0)],
            [], [Frame(0, 0), Frame(120, 1)], [], [], []);
        using var stream = new MemoryStream();
        MotionCaptureTakeCodec.Write(stream, take);
        stream.Position = 0;
        var skeleton = new AibouSkeleton
        {
            Joints = [new SkeletonJoint { Name = "head", ParentIndex = -1, RestLocalTransform = Transform.Identity }]
        };
        _replay = new MotionCaptureReplay(MotionCaptureTakeCodec.Read(stream), "speaker", skeleton);
        _pose = new SkeletonPose(skeleton);

        static MotionCaptureFrame Frame(long tick, float x) =>
            new("speaker", "pose", tick, 0, tick, Vector3.Zero, Quaternion.Identity,
                [CaptureBonePose.Create("head", Vector3.UnitX * x, Quaternion.Identity, Vector3.One)]);
    }

    public float Sample(long tick)
    {
        _replay.Evaluate(tick, _pose);
        return _pose.LocalPositions[0].X;
    }
}
