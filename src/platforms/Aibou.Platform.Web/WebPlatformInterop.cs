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

    internal static bool IsInitialized => _initialized;

    /// <summary>
    /// Imports the browser platform JavaScript module, binds active window and input callbacks, and attaches DOM listeners to the specified canvas element.
    /// </summary>
    public static async Task InitializeAsync(
        string canvasElementId,
        WebCanvasWindow window,
        WebInputState input,
        string moduleUrl = "../aibou-platform.js")
    {
        ArgumentNullException.ThrowIfNull(canvasElementId);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(input);

        _activeWindow = window;
        _activeInput = input;

        if (!_initialized)
        {
            await JSHost.ImportAsync("aibouPlatform", moduleUrl);
            _initialized = true;
        }

        Attach(canvasElementId);
    }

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
