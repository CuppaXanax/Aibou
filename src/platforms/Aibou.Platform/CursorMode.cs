namespace Aibou.Platform;

/// <summary>
/// Specifies the desired cursor visibility and capture behavior for an <see cref="IWindow"/>.
/// </summary>
public enum CursorMode : byte
{
    /// <summary>
    /// Displays the system cursor normally and allows it to move freely outside the window.
    /// </summary>
    Normal = 0,

    /// <summary>
    /// Hides the system cursor while it is over the client area without confining it.
    /// </summary>
    Hidden = 1,

    /// <summary>
    /// Hides and confines the cursor to the client area and delivers relative raw mouse motion deltas.
    /// </summary>
    Captured = 2
}
