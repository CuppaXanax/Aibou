using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.IntegrationTests;

internal static class ReleaseEvidenceProbeReports
{
    private const string FixtureRootVariable = "AIBOU_RELEASE_FIXTURE_ROOT";

    public static string? FixtureRoot => Environment.GetEnvironmentVariable(FixtureRootVariable);

    public static bool IsEnabled => !string.IsNullOrWhiteSpace(FixtureRoot);

    public static void Write(
        string scenarioId,
        string runner,
        Dictionary<string, double> metrics,
        Dictionary<string, string>? details = null)
    {
        string root = FixtureRoot
            ?? throw new InvalidOperationException($"{FixtureRootVariable} is required to record release evidence.");
        string directory = Path.Combine(root, "artifacts", scenarioId);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "verify.json");
        var report = new ReleaseEvidenceProbeReport(1, scenarioId, runner, "passed", metrics, details);
        File.WriteAllText(path, JsonSerializer.Serialize(report, ReleaseEvidenceJsonContext.Default.ReleaseEvidenceProbeReport));
    }
}

internal sealed record ReleaseEvidenceProbeReport(
    int FormatVersion,
    string Id,
    string Runner,
    string Status,
    Dictionary<string, double> Metrics,
    Dictionary<string, string>? Details);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReleaseEvidenceProbeReport))]
internal partial class ReleaseEvidenceJsonContext : JsonSerializerContext;
