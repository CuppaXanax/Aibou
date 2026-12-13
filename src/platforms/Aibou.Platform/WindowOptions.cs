namespace Aibou.Platform;

/// <summary>
/// Configures initial dimensions, title, and windowing behavior for a platform window.
/// </summary>
public sealed class WindowOptions
{
    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = "Aibou";
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; set; } = 1280;
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; set; } = 720;
    /// <summary>Gets or sets the resizable.</summary>
    public bool Resizable { get; set; } = true;
}
