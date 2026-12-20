using System.Globalization;
using System.Numerics;
using System.Text;
using Aibou.GameTest.Rendering;

namespace Aibou.Samples.Production;

/// <summary>
/// Renders reproducible lookdev stills: a key, side (terminator) and back (transmission) light for the authored look
/// and for the requested per-slot profiles, plus side-by-side A/B sheets. No blink or expression is required.
/// </summary>
/// <remarks>
/// <see cref="LookdevLook.Production"/> additionally resolves every still from <c>scale</c>² × <c>spatial</c> jittered
/// samples in linear light, art-directs the materials, frames the posed figure, and writes a three-panel A/B sheet with a
/// difference heat map, per-slot isolation and <c>stats.txt</c>.
/// </remarks>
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
    public static int Run(string path, string output, int width, int height, int scale, int spatial, LookdevPlan plan,
        LookdevFraming framing, bool ab, LookdevLook look)
    {
        Console.OutputEncoding = Encoding.UTF8;
        bool production = look == LookdevLook.Production;
        int renderWidth = checked(width * scale);
        int renderHeight = checked(height * scale);
        using var stage = new AvatarStage(path, (uint)renderWidth, (uint)renderHeight, cinematic: false,
            requireExpressions: false, production: production);
        string slots = LookdevPlan.Describe(stage.Slots);
        Console.Write("Material slots:" + Environment.NewLine + slots);
        File.WriteAllText(Path.Combine(output, "slots.txt"), slots, new UTF8Encoding(false));
        plan.Validate(stage.Slots);
        stage.Frame(framing, renderWidth / (float)renderHeight);
        var sampler = new Sampler(stage, renderWidth, renderHeight, production ? scale : 1, production ? spatial : 1, production);
        if (production)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Production look: {width}x{height} from {scale}x supersampling and {spatial} jittered sample(s) per pixel."));
        }

        var stats = new StringBuilder();
        GameTestFrameCapture? authored = null;
        foreach (var (name, direction, intensity) in production ? ProductionLook.Lights : Lights)
        {
            stage.SetSun(direction, intensity);
            if (plan.IsEmpty || ab)
            {
                stage.ClearProfiles();
                authored = sampler.Capture(Path.Combine(output, name + "-authored.png"));
            }

            if (plan.IsEmpty)
            {
                continue;
            }

            int applied = stage.ApplyProfiles(plan);
            var profiled = sampler.Capture(Path.Combine(output, name + "-profiled.png"));
            if (!ab || authored is null)
            {
                Console.WriteLine($"{name}: {applied} primitive(s) use {plan.Fingerprint()}");
                continue;
            }

            GameTestImageDifference difference = GameTestImageComparison.Compare(authored, profiled);
            string line = string.Create(CultureInfo.InvariantCulture,
                $"{name}: {applied} primitive(s) use {plan.Fingerprint()}; mean RGB difference {profiled.MeanRgbDifference(authored):F3}; {difference}");
            Console.WriteLine(line);
            stats.AppendLine(line);
            if (difference.ChangedFraction < ProductionLook.NoOpChangedFraction)
            {
                string warning = string.Create(CultureInfo.InvariantCulture,
                    $"WARNING {name}: only {difference.ChangedFraction:P2} of pixels changed; this A/B is effectively a no-op. Check --targets and whether the profile differs from the authored shading.");
                Console.WriteLine(warning);
                stats.AppendLine(warning);
            }

            if (!production)
            {
                SaveSideBySide(authored, profiled, Path.Combine(output, name + "-ab.png"));
                continue;
            }

            var heatmap = GameTestImageComparison.CreateDifferenceHeatmap(authored, profiled);
            Save(heatmap, Path.Combine(output, name + "-diff.png"));
            Save(GameTestImageComparison.CreateSheet(authored, profiled, heatmap), Path.Combine(output, name + "-ab.png"));
            if (name == "key")
            {
                IsolateSlots(stage, sampler, plan, stats);
            }
        }

        stage.ClearProfiles();
        if (stats.Length != 0)
        {
            string file = Path.Combine(output, "stats.txt");
            File.WriteAllText(file, stats.ToString(), new UTF8Encoding(false));
            Console.WriteLine(file);
        }

        return 0;
    }

    /// <summary>
    /// Renders the profile on one authored slot at a time against the authored look, so a sheet that changes everywhere
    /// (or nowhere) can be traced to the slots responsible. Uses one sample per pixel to keep the sweep cheap.
    /// </summary>
    private static void IsolateSlots(AvatarStage stage, Sampler sampler, LookdevPlan plan, StringBuilder stats)
    {
        stage.ClearProfiles();
        GameTestFrameCapture baseline = sampler.CaptureQuick();
        stats.AppendLine("Per-slot isolation (key light, 1 sample per pixel):");
        foreach (var group in stage.Slots.GroupBy(s => (s.Slot, s.Name)).OrderBy(g => g.Key.Slot))
        {
            if (!plan.TryGetProfile(group.First(), out var profile))
            {
                continue;
            }

            stage.ApplySingleProfile(group, profile, plan);
            GameTestImageDifference difference = GameTestImageComparison.Compare(baseline, sampler.CaptureQuick());
            string line = string.Create(CultureInfo.InvariantCulture,
                $"  {group.Key.Slot,3}  {group.Key.Name} = {profile}: {difference.ChangedFraction:P2} changed, RMSE {difference.RootMeanSquareError:F3}");
            Console.WriteLine(line);
            stats.AppendLine(line);
        }

        stage.ClearProfiles();
    }

    private static void Save(GameTestFrameCapture frame, string file)
    {
        frame.SavePng(file);
        Console.WriteLine(file);
    }

    private static void SaveSideBySide(GameTestFrameCapture left, GameTestFrameCapture right, string file)
    {
        int width = (int)left.Width;
        int height = (int)left.Height;
        int row = width * 4;
        byte[] sheet = new byte[row * 2 * height];
        for (int y = 0; y < height; y++)
        {
            left.RgbaPixels.Slice(y * row, row).CopyTo(sheet.AsSpan(y * row * 2));
            right.RgbaPixels.Slice(y * row, row).CopyTo(sheet.AsSpan(y * row * 2 + row));
        }

        Save(new GameTestFrameCapture((uint)(width * 2), (uint)height, sheet), file);
    }

    /// <summary>Renders stills, optionally supersampled and jittered, after reapplying production art direction.</summary>
    private sealed class Sampler(AvatarStage stage, int renderWidth, int renderHeight, int factor, int spatial, bool production)
    {
        private readonly byte[] _pixels = new byte[renderWidth * renderHeight * 4];

        public GameTestFrameCapture Capture(string file)
        {
            GameTestFrameCapture frame = Resolve(spatial);
            if (frame.CountDistinctRgbColors() < 2)
            {
                throw new InvalidOperationException($"Empty lookdev frame: {file}. Try --framing full.");
            }

            Save(frame, file);
            return frame;
        }

        public GameTestFrameCapture CaptureQuick() => Resolve(1);

        private GameTestFrameCapture Resolve(int samples)
        {
            if (production)
            {
                // Profile overrides re-resolve derived materials, so art direction is reapplied before every still.
                stage.ApplyArtDirection(factor);
            }

            // The first tick after a material or light change settles shadow and per-object uploads.
            stage.SetJitter(null);
            stage.Render(0, 0, _pixels);
            if (factor == 1 && samples == 1)
            {
                stage.Render(0, 0, _pixels);
                return new GameTestFrameCapture((uint)renderWidth, (uint)renderHeight, _pixels);
            }

            var resolver = new GameTestSupersampleResolver((uint)renderWidth, (uint)renderHeight, factor);
            try
            {
                for (int i = 0; i < samples; i++)
                {
                    stage.SetJitter(samples == 1 ? null : GameTestSupersampleResolver.GetSampleOffset(i));
                    stage.Render(0, 0, _pixels);
                    resolver.Add(_pixels);
                }
            }
            finally
            {
                stage.SetJitter(null);
            }

            return resolver.Resolve();
        }
    }
}
