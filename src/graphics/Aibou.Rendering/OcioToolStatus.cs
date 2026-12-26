namespace Aibou.Rendering;

/// <summary>Status of an optional OpenColorIO tool invocation.</summary>
public enum OcioToolStatus : byte
{
    /// <summary>The configured display/view LUT was baked and validated.</summary>
    Succeeded,
    /// <summary>The optional <c>ociobakelut</c> executable is not installed or was not found.</summary>
    MissingDependency,
    /// <summary>The config, output path, color-space, display, view, or LUT size is invalid.</summary>
    InvalidInput,
    /// <summary>The baker failed or did not produce a valid Resolve .cube LUT.</summary>
    Failed
}
