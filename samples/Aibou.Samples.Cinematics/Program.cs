using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Cinematics;
using Aibou.Cinematics.Animation;
using Aibou.Core.Time;

var rate = new FrameRate(30);
var curve = new FloatCurve();
curve.AddKey(0f, -1f);
curve.AddKey(4f, 1f);
var sequence = new SequenceDefinition(rate, 120)
    .AddFloatClip("Seed-san.x", 0, 120, curve)
    .AddEvent(30, "camera-cut")
    .AddCameraShot(0, 120, CameraRig.Dolly(Vector3.Zero, new Vector3(10, 0, 0), Quaternion.Identity));

float seedSanX = 0f;
SequencePlayer player = sequence.Prepare().CreatePlayer(new SequenceFloatBinding("Seed-san.x", () => seedSanX, value => seedSanX = value));
long frame = 45;
player.Seek(frame);
CameraPose camera = player.SampleCamera(frame, new(Vector3.Zero, Quaternion.Identity, 50f));
Console.WriteLine($"{ "Seed-san" } | {new Timecode(frame, rate)} | x={seedSanX:F3} | camera-x={camera.Position.X:F3}");
