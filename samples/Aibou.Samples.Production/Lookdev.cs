using System.Numerics;
using System.Text;
using Aibou.GameTest.Rendering;

namespace Aibou.Samples.Production;

/// <summary>
/// Renders reproducible lookdev stills: a key, side (terminator) and back (transmission) light for the authored look
/// and for the requested per-slot profiles, plus side-by-side A/B sheets. No blink or expression is required.
/// </summary>
internal static class Lookdev
{
    private static readonly (string Name, Vector3 Direction, float Intensity)[] Lights =
    [
        ("key", new Vector3(-.45f, -.65f, -.6f), 2.8f),
        ("side", new Vector3(-1f, -.2f, .05f), 2.8f),
        // The avatar faces +Z, so a light travelling toward +Z rims the silhouette and drives transmission.
        ("back", new Vector3(.3f, -.35f, .9f), 3.2f)
    ];

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
    public static int Run(string path, string output, int width, int height, int scale, LookdevPlan plan,
        LookdevFraming framing, bool ab)
    {
        Console.OutputEncoding = Encoding.UTF8;
        int renderWidth = checked(width * scale);
        int renderHeight = checked(height * scale);
        using var stage = new AvatarStage(path, (uint)renderWidth, (uint)renderHeight, cinematic: false, requireExpressions: false);
        string slots = LookdevPlan.Describe(stage.Slots);
        Console.Write("Material slots:" + Environment.NewLine + slots);
        File.WriteAllText(Path.Combine(output, "slots.txt"), slots, new UTF8Encoding(false));
        plan.Validate(stage.Slots);
        stage.Frame(framing, renderWidth / (float)renderHeight);

        byte[] authored = new byte[renderWidth * renderHeight * 4];
        byte[] profiled = new byte[authored.Length];
        foreach (var (name, direction, intensity) in Lights)
        {
            stage.SetSun(direction, intensity);
            if (plan.IsEmpty || ab)
            {
                stage.ClearProfiles();
                Capture(stage, authored, renderWidth, renderHeight, Path.Combine(output, name + "-authored.png"));
            }

            if (plan.IsEmpty)
            {
                continue;
            }

            int applied = stage.ApplyProfiles(plan);
            var frame = Capture(stage, profiled, renderWidth, renderHeight, Path.Combine(output, name + "-profiled.png"));
            if (!ab)
            {
                Console.WriteLine($"{name}: {applied} primitive(s) use {plan.Fingerprint()}");
                continue;
            }

            var baseline = new GameTestFrameCapture((uint)renderWidth, (uint)renderHeight, authored);
            Console.WriteLine($"{name}: {applied} primitive(s) use {plan.Fingerprint()}; mean RGB difference {frame.MeanRgbDifference(baseline):F3}");
            SaveSideBySide(authored, profiled, renderWidth, renderHeight, Path.Combine(output, name + "-ab.png"));
        }

        stage.ClearProfiles();
        return 0;
    }

    private static GameTestFrameCapture Capture(AvatarStage stage, byte[] pixels, int width, int height, string file)
    {
        // The first tick after a material or light change settles shadow and per-object uploads.
        stage.Render(0, 0, pixels);
        stage.Render(0, 0, pixels);
        var frame = new GameTestFrameCapture((uint)width, (uint)height, pixels);
        if (frame.CountDistinctRgbColors() < 2)
        {
            throw new InvalidOperationException($"Empty lookdev frame: {file}. Try --framing full.");
        }

        frame.SavePng(file);
        Console.WriteLine(file);
        return frame;
    }

    private static void SaveSideBySide(byte[] left, byte[] right, int width, int height, string file)
    {
        int row = width * 4;
        byte[] sheet = new byte[row * 2 * height];
        for (int y = 0; y < height; y++)
        {
            left.AsSpan(y * row, row).CopyTo(sheet.AsSpan(y * row * 2));
            right.AsSpan(y * row, row).CopyTo(sheet.AsSpan(y * row * 2 + row));
        }

        new GameTestFrameCapture((uint)(width * 2), (uint)height, sheet).SavePng(file);
        Console.WriteLine(file);
    }
}
