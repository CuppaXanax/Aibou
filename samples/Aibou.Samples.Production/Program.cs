using Aibou.GameTest.Rendering;
using Aibou.Samples.Production;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Aibou.Samples.Production <avatar.vrm> <output-directory>");
    return 2;
}

if (!OperatingSystem.IsWindowsVersionAtLeast(10))
{
    throw new PlatformNotSupportedException("The D3D12 avatar sample requires Windows 10 or later.");
}

const int width = 480;
const int height = 270;
Directory.CreateDirectory(args[1]);
using var stage = new AvatarStage(args[0], width, height);
byte[] pixels = new byte[width * height * 4];
GameTestFrameCapture? rest = null;
GameTestFrameCapture? previous = null;
foreach (var (name, yaw, blink) in new[] { ("rest", 0f, 0f), ("turn", 0.45f, 0f), ("blink", 0.45f, 1f) })
{
    stage.Render(yaw, blink, pixels);
    var frame = new GameTestFrameCapture(width, height, pixels);
    if (frame.CountDistinctRgbColors() < 2 || (previous is not null && frame.MeanRgbDifference(previous) == 0))
    {
        throw new InvalidOperationException($"Empty or unchanged pose: {name}.");
    }

    rest ??= frame;
    previous = frame;
    frame.SavePng(Path.Combine(args[1], name + ".png"));
}

stage.Render(0, 0, pixels);
if (!pixels.AsSpan().SequenceEqual(rest!.RgbaPixels))
{
    throw new InvalidOperationException("Restoring the initial pose changed the output.");
}

return 0;
