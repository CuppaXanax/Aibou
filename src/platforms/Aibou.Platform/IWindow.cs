namespace Aibou.Platform;

/// <summary>
/// Represents a native OS presentation window capable of pumping platform events, managing cursor capture, and reporting resize changes.
/// </summary>
public interface IWindow : IDisposable
{
    /// <summary>Gets the native handle.</summary>
    nint NativeHandle { get; }
    /// <summary>Gets the width.</summary>
    uint Width { get; }
    /// <summary>Gets the height.</summary>
    uint Height { get; }
    /// <summary>Gets the DPI scale.</summary>
    float DpiScale { get; }
    /// <summary>Gets the is closing.</summary>
    bool IsClosing { get; }

    /// <summary>
    /// Gets or sets the requested cursor visibility and capture mode.
    /// </summary>
    CursorMode CursorMode { get; set; }

    /// <summary>
    /// Gets or sets the requested cursor shape. Platforms without a shape cursor use the default cursor.
    /// </summary>
    PlatformCursor Cursor
    {
        get => PlatformCursor.Default;
        set { }
    }

    /// <summary>
    /// Gets a value indicating whether the cursor is currently captured by the platform (asynchronous and revocable on Web).
    /// </summary>
    bool IsCursorCaptured { get; }

    /// <summary>
    /// Gets a value indicating whether the window currently has input focus.
    /// </summary>
    bool HasFocus { get; }

    /// <summary>Processes pending window-system events and updates input state.</summary>
    bool PumpEvents();
    /// <summary>Attempts to consume resize.</summary>
    bool TryConsumeResize(out uint width, out uint height);
}
