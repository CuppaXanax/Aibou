namespace Aibou.Rendering;

/// <summary>Outcome and process diagnostics for an OCIO display/view bake.</summary>
public sealed class OcioBakeResult
{
    /// <summary>Creates a result for an OCIO display/view bake attempt.</summary>
    public OcioBakeResult(
        OcioToolStatus status,
        string? outputPath,
        int? exitCode,
        string standardOutput,
        string standardError)
    {
        Status = status;
        OutputPath = outputPath;
        ExitCode = exitCode;
        StandardOutput = standardOutput;
        StandardError = standardError;
    }

    /// <summary>Gets the operation status.</summary>
    public OcioToolStatus Status { get; }
    /// <summary>Gets the requested output path, if one was resolved.</summary>
    public string? OutputPath { get; }
    /// <summary>Gets the tool exit code, if the process ran.</summary>
    public int? ExitCode { get; }
    /// <summary>Gets standard output from the optional OCIO tool.</summary>
    public string StandardOutput { get; }
    /// <summary>Gets standard error or an adapter diagnostic.</summary>
    public string StandardError { get; }
    /// <summary>Whether a validated baked LUT was produced.</summary>
    public bool Succeeded => Status == OcioToolStatus.Succeeded;
}
