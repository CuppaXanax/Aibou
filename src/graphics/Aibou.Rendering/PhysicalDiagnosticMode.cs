namespace Aibou.Rendering;

/// <summary>Selects optional physical imaging diagnostics.</summary>
public enum PhysicalDiagnosticMode : uint
{
    /// <summary>Display the normal post-processed image.</summary>
    None = 0,
    /// <summary>Color-code unexposed scene luminance by log2 value.</summary>
    FalseColorLuminance = 1
}
