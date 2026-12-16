using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Time;

string outputPath = args.Length == 0 ? Path.Combine(Environment.CurrentDirectory, "seed-san.aiboutake") : args[0];
FrameRate sessionRate = new(30);
CaptureBonePose[] bones =
[
    CaptureBonePose.Create("Hips", Vector3.Zero, Quaternion.Identity, Vector3.One),
    CaptureBonePose.Create("Spine", new Vector3(0f, 0.5f, 0f), Quaternion.Identity, Vector3.One)
];
MotionCaptureFrame[] frames =
[
    new MotionCaptureFrame("Seed-san", "vmc-main", 0, 0, 0, Vector3.Zero, Quaternion.Identity, bones, [CaptureScalarChannel.Create("Joy", 0f)]),
    new MotionCaptureFrame("Seed-san", "vmc-main", 15, 0, 1, new Vector3(0.5f, 0f, 0f), Quaternion.Identity, bones, [CaptureScalarChannel.Create("Joy", 0.5f)]),
    new MotionCaptureFrame("Seed-san", "vmc-main", 30, 0, 2, new Vector3(1f, 0f, 0f), Quaternion.Identity, bones, [CaptureScalarChannel.Create("Joy", 1f)])
];
var audio = new CaptureAudioTrack("Seed-san", "dialogue", 0, new FrameRate(48000), 1, [0f, 0.25f, 0.5f, 0.25f]);
var take = new MotionCaptureTake(
    sessionRate,
    ["Seed-san"],
    [new CaptureClockMapping("vmc-main", 1_000, new FrameRate(120), 0)],
    [new CaptureActorCalibration("Seed-san", Vector3.Zero, Quaternion.Identity, 1f)],
    frames,
    [audio],
    [CaptureMarker.Create(15, "dialogue", "hello")],
    [CaptureGap.Create("vmc-main", 31, 32)]);

await using (FileStream destination = File.Create(outputPath))
{
    MotionCaptureTakeCodec.Write(destination, take);
}

await using FileStream source = File.OpenRead(outputPath);
MotionCaptureTake restored = MotionCaptureTakeCodec.Read(source);
var skeleton = new AibouSkeleton
{
    Joints =
    [
        new SkeletonJoint { Name = "Hips", ParentIndex = -1, RestLocalTransform = new Transform(Vector3.Zero, Quaternion.Identity, Vector3.One) },
        new SkeletonJoint { Name = "Spine", ParentIndex = 0, RestLocalTransform = new Transform(new Vector3(0f, 0.5f, 0f), Quaternion.Identity, Vector3.One) }
    ]
};
var replay = new MotionCaptureReplay(restored, "Seed-san", skeleton);
var pose = new SkeletonPose(skeleton);
replay.Evaluate(15, pose);
CaptureScalarChannel[] expression = new CaptureScalarChannel[1];
replay.CopyChannelsAt(15, expression, out _);
Console.WriteLine($"Seed-san take round-tripped: {restored.Frames.Length} poses, {restored.AudioTracks[0].SampleFrameCount} audio frames.");
Console.WriteLine($"Replay at 0.5 s: root X={replay.RootPosition.X:F2}, Joy={expression[0].Value:F2}, joints={pose.JointCount}; output={outputPath}");
