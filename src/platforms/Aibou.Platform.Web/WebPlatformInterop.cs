using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Aibou.Platform.Web;

/// <summary>
/// Provides JavaScript module interop for browser Pointer Lock, cursor visibility, focus tracking, and pointer movement callbacks.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebPlatformInterop
{
    private static bool _initialized;
    private static WebCanvasWindow? _activeWindow;
    private static WebInputState? _activeInput;

    internal static bool IsActive(WebCanvasWindow window) => _initialized && ReferenceEquals(_activeWindow, window);

    /// <summary>
    /// Imports the browser platform JavaScript module, binds active window and input callbacks, and attaches DOM listeners to the specified canvas element.
    /// </summary>
    /// <remarks>One window owns the exported callbacks per browser runtime. Dispose it before binding another canvas.</remarks>
    public static async Task InitializeAsync(
        string canvasElementId,
        WebCanvasWindow window,
        WebInputState input,
        string moduleUrl = "../aibou-platform.js")
    {
        ArgumentNullException.ThrowIfNull(canvasElementId);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(input);

        if (!string.Equals(canvasElementId, window.CanvasElementId, StringComparison.Ordinal))
        {
            throw new ArgumentException("The canvas ID must match the window.", nameof(canvasElementId));
        }

        ObjectDisposedException.ThrowIf(window.IsClosing, window);
        if (_activeWindow is not null)
        {
            throw new InvalidOperationException("Dispose the active browser window before attaching another canvas.");
        }

        _activeWindow = window;
        try
        {
            if (!_initialized)
            {
                await JSHost.ImportAsync("aibouPlatform", moduleUrl);
                _initialized = true;
            }
            ObjectDisposedException.ThrowIf(!ReferenceEquals(window, _activeWindow), window);
            Attach(canvasElementId);
            _activeInput = input;
        }
        catch
        {
            if (ReferenceEquals(window, _activeWindow))
            {
                _activeWindow = null;
            }

            throw;
        }
    }

    internal static void Release(WebCanvasWindow window)
    {
        if (!ReferenceEquals(window, _activeWindow))
        {
            return;
        }

        _activeWindow = null;
        _activeInput = null;
        if (_initialized)
        {
            Detach(window.CanvasElementId);
        }
    }

    [JSImport("detach", "aibouPlatform")]
    internal static partial void Detach(string canvasElementId);

    [JSImport("attach", "aibouPlatform")]
    internal static partial void Attach(string canvasElementId);

    [JSImport("setCursorMode", "aibouPlatform")]
    internal static partial void SetCursorMode(string canvasElementId, int cursorMode);

    [JSExport]
    internal static void OnPointerLockChanged(bool isLocked) =>
        _activeWindow?.NotifyPointerLockChanged(isLocked);

    [JSExport]
    internal static void OnFocusChanged(bool hasFocus) =>
        _activeWindow?.NotifyFocusChanged(hasFocus);

    [JSExport]
    internal static void OnPointerMove(float x, float y, float movementX, float movementY) =>
        _activeInput?.OnDomPointerMove(x, y, movementX, movementY);
}
