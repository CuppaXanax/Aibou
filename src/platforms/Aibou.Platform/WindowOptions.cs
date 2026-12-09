namespace Aibou.Platform;

/// <summary>
/// Configures initial dimensions, title, and windowing behavior for a platform window.
/// </summary>
public sealed class WindowOptions
{
    public string Title { get; set; } = "Aibou";
    public uint Width { get; set; } = 1280;
    public uint Height { get; set; } = 720;
    public bool Resizable { get; set; } = true;
}
