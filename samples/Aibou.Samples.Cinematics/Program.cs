using System.Numerics;
using Aibou.Cinematics;
using Aibou.Cinematics.Animation;
using Aibou.Content.Importers;
using Aibou.Core.Time;
using Aibou.Samples.Cinematics;

if (args.Length > 1)
{
    Console.Error.WriteLine("Usage: Aibou.Samples.Cinematics [path-to-avatar.vrm]");
    Environment.ExitCode = 2;
    return;
}

string assetPath = args.Length == 1 ? args[0] : Path.Combine("assets", "Seed-san.vrm");
if (!File.Exists(assetPath))
{
    Console.Error.WriteLine($"Provide a real VRM asset path. The file was not found: {Path.GetFullPath(assetPath)}");
    Environment.ExitCode = 2;
    return;
}

await using FileStream assetStream = File.OpenRead(assetPath);
AibouModelPackage model = await new VrmAssetImporter().ImportModelAsync(Path.GetFullPath(assetPath), assetStream);
var rate = new FrameRate(30);
CameraLens lens = CameraLens.FromVerticalFieldOfView(50f, apertureFNumber: 2f, focusDistanceMeters: 3f);
var sequence = new SequenceDefinition(rate, 120)
    .AddEvent(30, "camera-cut")
    .AddCameraShot(0, 120, CameraRig.Dolly(Vector3.Zero, new Vector3(10, 0, 0), Quaternion.Identity, lens));

SequencePlayer player = sequence.Prepare().CreatePlayer();
long frame = 45;
player.Seek(frame);
CameraPose camera = player.SampleCamera(frame, new(Vector3.Zero, Quaternion.Identity, lens));
string modelName = string.IsNullOrWhiteSpace(model.Name) ? Path.GetFileNameWithoutExtension(assetPath) : model.Name;
SequencePlan plan = sequence.Prepare();
var replaySimulation = new ReplaySampleSimulation();
using (var replay = new SequenceReplay<ReplaySampleSimulation.State>(
           plan, replaySimulation, new FrameRate(60), replaySimulation,
           checkpointCapacity: 8, checkpointInterval: 30, preRollSteps: 30))
{
    replay.ReplayTo(frame);
    ReplaySampleSimulation.State forward = replaySimulation.Capture();
    replay.ReplayTo(15);
    replay.ReplayTo(frame);
    ReplaySampleSimulation.State sought = replaySimulation.Capture();
    Console.WriteLine($"{modelName} | meshes={model.Meshes.Count} | nodes={model.Nodes.Count} | {new Timecode(frame, rate)} | camera-x={camera.Position.X:F3} | preview-forward-x={forward.PreviewX:F3} | preview-after-reverse-seek-x={sought.PreviewX:F3}");
}
