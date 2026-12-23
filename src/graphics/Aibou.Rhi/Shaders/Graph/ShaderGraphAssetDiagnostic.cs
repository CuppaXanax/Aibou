namespace Aibou.Rhi.Shaders.Graph;

/// <summary>Describes a graph asset creation or decoding issue.</summary>
public sealed class ShaderGraphAssetDiagnostic
{
    /// <summary>Creates a graph asset diagnostic.</summary>
    public ShaderGraphAssetDiagnostic(string code, string message, bool isRuntimeOnly = false)
    {
        Code = code;
        Message = message;
        IsRuntimeOnly = isRuntimeOnly;
    }

    /// <summary>Gets the stable diagnostic code.</summary>
    public string Code { get; }

    /// <summary>Gets the diagnostic message.</summary>
    public string Message { get; }

    /// <summary>Gets whether this graph can only be constructed for runtime use and cannot be cooked in its current form.</summary>
    public bool IsRuntimeOnly { get; }
}
