using System.Globalization;

namespace Aibou.Benchmarks.GameplayGc;

internal sealed record GameplayOptions(
    RaidMode Mode, int Seed, int Actors, int Entities, int Hz, int Frames, int Warmup,
    int HeapMiB, int ChurnKiB, bool Paced, bool Render, bool Scripts, string Latency, string? Output)
{
    internal const string Usage = """
        --gameplay-gc [--mode linq|zlinq|loop] [--seed 42] [--actors 1000] [--entities 10000]
          [--hz 60|120] [--frames 3600] [--warmup 300] [--heap-mib 64] [--churn-kib 0]
          [--unpaced] [--render] [--scripts] [--latency default|interactive|lowlatency] [--output result.json]
        The portable worker accepts the same options without --gameplay-gc (no --render).
        """;

    internal static GameplayOptions Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            string value = "true";
            if (key is not ("--render" or "--unpaced" or "--scripts"))
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Missing value for {key}.");
                }

                value = args[i];
            }

            if (!values.TryAdd(key, value))
            {
                throw new ArgumentException($"Duplicate option {key}.");
            }
        }

        int Number(string key, int fallback, int min, int max)
        {
            if (!values.Remove(key, out string? value))
            {
                return fallback;
            }

            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max
                ? n : throw new ArgumentException($"{key} must be an integer in [{min}, {max}].");
        }

        var mode = values.Remove("--mode", out string? name) ? name.ToLowerInvariant() switch
        {
            "linq" => RaidMode.Linq,
            "zlinq" => RaidMode.ZLinq,
            "loop" => RaidMode.Loop,
            _ => throw new ArgumentException("Unknown gameplay mode.")
        } : RaidMode.Linq;
        int hz = Number("--hz", 60, 60, 120);
        if (hz is not (60 or 120))
        {
            throw new ArgumentException("--hz must be 60 or 120.");
        }

        int actors = Number("--actors", 1000, 16, 10000);
        int entities = Number("--entities", 10000, actors, 1_000_000);
        string latency = values.Remove("--latency", out var setting) ? setting : "default";
        if (latency is not ("default" or "interactive" or "lowlatency"))
        {
            throw new ArgumentException("Unknown GC latency mode.");
        }

        values.Remove("--output", out var output);
        var options = new GameplayOptions(mode, Number("--seed", 42, 1, int.MaxValue), actors, entities, hz,
            Number("--frames", 60 * hz, 1, 1_000_000), Number("--warmup", 5 * hz, 0, 100_000),
            Number("--heap-mib", 64, 0, 4096), Number("--churn-kib", 0, 0, 10240),
            !values.Remove("--unpaced"), values.Remove("--render"), values.Remove("--scripts"), latency, output);
        return values.Count == 0 ? options : throw new ArgumentException($"Unknown option {values.Keys.First()}.");
    }
}
