using System.Globalization;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string usage = """
    Compare-RenderProfiles.cs <current.json> [--baseline file.json] [--min-samples 30]
        [--limit metric:p95=value] [--regression metric:p95=percent]
    Statistics: mean, p50, p95, p99, max. Repeat gates as needed.
    Exit: 0 within limits, 1 regression or insufficient samples, 2 invalid input.
    """;
if (args is ["--help"])
{
    Console.WriteLine(usage);
    return 0;
}

try
{
    if (args.Length % 2 != 1)
    {
        throw new ArgumentException(usage);
    }
    var current = Read(args[0]);
    Profile? baseline = null;
    int minimum = 30;
    var gates = new List<(bool Relative, string Metric, string Stat, double Limit)>();
    for (int i = 1; i < args.Length; i += 2)
    {
        string option = args[i], value = args[i + 1];
        switch (option)
        {
            case "--baseline" when baseline is null:
                baseline = Read(value);
                if (current.Identity != baseline.Identity)
                {
                    throw new ArgumentException("Scenario, backend, output dimensions and window length must match.");
                }
                break;
            case "--min-samples" when int.TryParse(value, out int count) && count > 0:
                minimum = count;
                break;
            case "--limit" or "--regression":
                int equals = value.LastIndexOf('=');
                int colon = value.LastIndexOf(':');
                if (colon <= 0 || equals <= colon || !double.TryParse(value.AsSpan(equals + 1),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double limit) || !double.IsFinite(limit) || limit < 0)
                {
                    throw new ArgumentException(usage);
                }
                string stat = value[(colon + 1)..equals];
                if (stat is not ("mean" or "p50" or "p95" or "p99" or "max"))
                {
                    throw new ArgumentException(usage);
                }
                gates.Add((option == "--regression", value[..colon], stat, limit));
                break;
            default:
                throw new ArgumentException(usage);
        }
    }
    if (baseline is null && gates.Any(g => g.Relative))
    {
        throw new ArgumentException("A regression gate requires --baseline.");
    }

    Console.WriteLine(current.Identity);
    Console.WriteLine("     N       mean        p50        p95        p99        max   delta-p95  metric");
    foreach (string key in current.Series.Keys.Union(baseline?.Series.Keys.AsEnumerable() ?? []).Order(StringComparer.Ordinal))
    {
        if (!current.Series.TryGetValue(key, out var data) || data.Count == 0)
        {
            Console.WriteLine($"unavailable                                                                {key}");
            continue;
        }
        string delta = baseline is not null && baseline.Series.TryGetValue(key, out var old) && old.Count > 0
            ? (Stat(data, "p95") - Stat(old, "p95")).ToString("+0.####;-0.####;0") : "-";
        Console.WriteLine($"{data.Count,6} {data.Average(),10:F4} {Stat(data,"p50"),10:F4} {Stat(data,"p95"),10:F4} {Stat(data,"p99"),10:F4} {data[^1],10:F4} {delta,11}  {key}");
    }
    bool failed = false;
    foreach (var gate in gates)
    {
        string key = gate.Metric;
        double ceiling = gate.Limit;
        if (gate.Relative)
        {
            if (!baseline!.Series.TryGetValue(key, out var previous) || previous.Count < minimum)
            {
                Console.Error.WriteLine($"FAIL {key}: need {minimum} baseline samples.");
                failed = true;
                continue;
            }
            ceiling = Stat(previous, gate.Stat) * (1 + gate.Limit / 100);
        }
        if (!current.Series.TryGetValue(key, out var samples) || samples.Count < minimum)
        {
            Console.Error.WriteLine($"FAIL {key}: need {minimum} current samples.");
            failed = true;
            continue;
        }
        double actual = Stat(samples, gate.Stat);
        failed |= actual > ceiling;
        Console.WriteLine($"{(actual > ceiling ? "FAIL" : "PASS")} {key}:{gate.Stat} = {actual:G8}, ceiling {ceiling:G8}");
    }
    return failed ? 1 : 0;
}
catch (Exception error) when (error is ArgumentException or IOException or JsonException or InvalidOperationException
    or KeyNotFoundException or FormatException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

static double Stat(List<double> sorted, string stat) => stat switch
{
    "mean" => sorted.Average(),
    "max" => sorted[^1],
    _ => sorted[(int)Math.Ceiling(int.Parse(stat.AsSpan(1), CultureInfo.InvariantCulture) / 100d * sorted.Count) - 1]
};

static Profile Read(string path)
{
    using var file = File.OpenRead(path);
    using var document = JsonDocument.Parse(file, new JsonDocumentOptions { AllowDuplicateProperties = false });
    var root = document.RootElement;
    var frames = root.GetProperty("frames");
    var identity = (Scenario: root.GetProperty("scenario").GetString() ?? "", Backend: root.GetProperty("backend").GetString() ?? "",
        Width: root.GetProperty("width").GetUInt32(), Height: root.GetProperty("height").GetUInt32(), Count: frames.GetArrayLength());
    if (root.GetProperty("version").GetInt32() != 1 || identity.Count == 0 || identity.Width == 0 || identity.Height == 0 ||
        string.IsNullOrWhiteSpace(identity.Scenario) || string.IsNullOrWhiteSpace(identity.Backend))
    {
        throw new ArgumentException("Invalid render profile header.");
    }
    var series = new Dictionary<string, List<double>>(StringComparer.Ordinal);
    ulong? previous = null;
    foreach (var frame in frames.EnumerateArray())
    {
        ulong index = frame.GetProperty("index").GetUInt64();
        if (previous.HasValue && index != previous + 1 || !(frame.GetProperty("cpu.ms").GetDouble() > 0))
        {
            throw new ArgumentException("Expected consecutive completed frames.");
        }
        previous = index;
        foreach (var property in frame.EnumerateObject())
        {
            if (property.NameEquals("index"))
            {
                continue;
            }
            string key = property.Name;
            if (!series.TryGetValue(key, out var samples))
            {
                series.Add(key, samples = []);
            }
            if (property.Value.ValueKind == JsonValueKind.Null && key.StartsWith("gpu.ms/", StringComparison.Ordinal))
            {
                continue;
            }
            double value = property.Value.GetDouble();
            if (!double.IsFinite(value) || value < 0)
            {
                throw new ArgumentException($"Invalid measurement: {key}");
            }
            if (value != 0 || key != "gpu.ms")
            {
                samples.Add(value);
            }
        }
    }
    foreach (var samples in series.Values)
    {
        samples.Sort();
    }
    return new Profile(identity, series);
}

sealed record Profile((string Scenario, string Backend, uint Width, uint Height, int Count) Identity,
    Dictionary<string, List<double>> Series);
