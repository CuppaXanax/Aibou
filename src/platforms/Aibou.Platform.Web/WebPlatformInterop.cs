using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Collections.Concurrent;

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
    private static WebAccessibilitySettings? _activeAccessibilitySettings;
    private static WebPlatformAccessibilityTransport? _activeAccessibilityTransport;
    private static WebNavigationService? _activeNavigation;
    private const int DefaultBundleTimeoutMilliseconds = 60_000;
    private static int _nextBundleRequestId;
    private static readonly ConcurrentDictionary<int, TaskCompletionSource<byte[]>> BundleRequests = new();

    internal static bool IsActive(WebCanvasWindow window) => _initialized && ReferenceEquals(_activeWindow, window);
    internal static bool IsInitialized => _initialized;

    internal static void RegisterNavigationService(WebNavigationService navigation) =>
        _activeNavigation = navigation;

    internal static void UnregisterNavigationService(WebNavigationService navigation)
    {
        if (ReferenceEquals(_activeNavigation, navigation))
        {
            _activeNavigation = null;
        }
    }

    internal static bool TryRegisterAccessibilityTransport(WebPlatformAccessibilityTransport transport)
    {
        if (!_initialized || _activeWindow is null ||
            (_activeAccessibilityTransport is not null && !ReferenceEquals(_activeAccessibilityTransport, transport)))
        {
            return false;
        }

        _activeAccessibilityTransport = transport;
        return true;
    }

    internal static void UnregisterAccessibilityTransport(WebPlatformAccessibilityTransport transport)
    {
        if (ReferenceEquals(_activeAccessibilityTransport, transport))
        {
            _activeAccessibilityTransport = null;
        }
    }

    /// <summary>
    /// Imports the browser platform JavaScript module, binds active window and input callbacks, and attaches DOM listeners to the specified canvas element.
    /// </summary>
    /// <remarks>One window owns the exported callbacks per browser runtime. Dispose it before binding another canvas.</remarks>
    public static Task InitializeAsync(
        string canvasElementId,
        WebCanvasWindow window,
        WebInputState input,
        string moduleUrl = "../_content/Aibou.Platform.Web/aibou-platform.js")
        => InitializeAsync(canvasElementId, window, input, accessibilitySettings: null, moduleUrl);

    internal static async Task InitializeAsync(
        string canvasElementId,
        WebCanvasWindow window,
        WebInputState input,
        WebAccessibilitySettings? accessibilitySettings,
        string moduleUrl)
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
        _activeAccessibilitySettings = accessibilitySettings;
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
            SetPlatformCursor(canvasElementId, PlatformCursorCss.ToCssValue(window.Cursor));
            _activeNavigation?.NotifyLocationChanged(CurrentPath());
        }
        catch
        {
            if (ReferenceEquals(window, _activeWindow))
            {
                _activeWindow = null;
                _activeAccessibilitySettings = null;
                _activeNavigation = null;
            }

            throw;
        }
    }

    /// <summary>Fetches a cached bundle with a 60-second deadline per network attempt.</summary>
    public static Task<byte[]> FetchCachedBundleAsync(string url, string expectedSha256)
        => FetchCachedBundleAsync(url, expectedSha256, DefaultBundleTimeoutMilliseconds);

    /// <summary>Fetches a cached bundle with a positive timeout in milliseconds per network attempt.</summary>
    public static Task<byte[]> FetchCachedBundleAsync(string url, string expectedSha256, int timeoutMilliseconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        int requestId = Interlocked.Increment(ref _nextBundleRequestId);
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!BundleRequests.TryAdd(requestId, completion))
        {
            throw new InvalidOperationException("Could not register the web content bundle request.");
        }

        return FetchAndCompleteAsync(url, expectedSha256, requestId, timeoutMilliseconds, completion);
    }

    private static async Task<byte[]> FetchAndCompleteAsync(
        string url,
        string expectedSha256,
        int requestId,
        int timeoutMilliseconds,
        TaskCompletionSource<byte[]> completion)
    {
        try
        {
            await FetchCachedBundle(url, expectedSha256, requestId, timeoutMilliseconds);
            return await completion.Task;
        }
        finally
        {
            BundleRequests.TryRemove(requestId, out _);
        }
    }

    internal static void Release(WebCanvasWindow window)
    {
        if (!ReferenceEquals(window, _activeWindow))
        {
            return;
        }

        _activeAccessibilityTransport?.Detach();
        _activeWindow = null;
        _activeInput = null;
        _activeAccessibilitySettings = null;
        _activeAccessibilityTransport = null;
        _activeNavigation = null;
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

    [JSImport("setPlatformCursor", "aibouPlatform")]
    internal static partial void SetPlatformCursor(string canvasElementId, string cursor);

    [JSImport("currentPath", "aibouPlatform")]
    internal static partial string CurrentPath();

    [JSImport("navigate", "aibouPlatform")]
    internal static partial void Navigate(string path, bool replace);

    [JSImport("openExternalUrl", "aibouPlatform")]
    internal static partial void OpenExternalUrl(string url);

    [JSImport("readClipboardText", "aibouPlatform")]
    internal static partial Task<string> ReadClipboardTextAsync();

    [JSImport("writeClipboardText", "aibouPlatform")]
    internal static partial Task WriteClipboardTextAsync(string text);

    [JSImport("attachAccessibility", "aibouPlatform")]
    internal static partial bool AttachAccessibility(string canvasElementId, string treeJson);

    [JSImport("updateAccessibilityTree", "aibouPlatform")]
    internal static partial bool UpdateAccessibilityTree(string canvasElementId, string treeJson);

    [JSImport("announceAccessibility", "aibouPlatform")]
    internal static partial bool AnnounceAccessibility(string canvasElementId, string announcementJson);

    [JSImport("beginAccessibilityTextInput", "aibouPlatform")]
    internal static partial bool BeginAccessibilityTextInput(string canvasElementId, string snapshotJson);

    [JSImport("updateAccessibilityTextInput", "aibouPlatform")]
    internal static partial bool UpdateAccessibilityTextInput(string canvasElementId, string snapshotJson);

    [JSImport("endAccessibilityTextInput", "aibouPlatform")]
    internal static partial void EndAccessibilityTextInput(string canvasElementId, string stableId);

    [JSImport("detachAccessibility", "aibouPlatform")]
    internal static partial void DetachAccessibility(string canvasElementId);

    // JSImport's Task return tracks promise completion but does not marshal its resolved byte[] in an AOT-safe way.
    // Passing a request ID and returning the typed array through this JSExport callback avoids JSObject lifetime management.
    [JSImport("fetchCachedBundle", "aibouPlatform")]
    private static partial Task FetchCachedBundle(string url, string expectedSha256, int requestId, int timeoutMilliseconds);

    [JSExport]
    internal static Task OnBundleFetched(
        int requestId,
        [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] bytes)
    {
        if (BundleRequests.TryGetValue(requestId, out TaskCompletionSource<byte[]>? completion))
        {
            completion.TrySetResult(bytes);
        }

        return Task.CompletedTask;
    }

    [JSExport]
    internal static Task OnBundleFetchFailed(int requestId, string message)
    {
        if (BundleRequests.TryGetValue(requestId, out TaskCompletionSource<byte[]>? completion))
        {
            completion.TrySetException(new IOException(message));
        }

        return Task.CompletedTask;
    }

    [JSExport]
    internal static void OnPointerLockChanged(bool isLocked) =>
        _activeWindow?.NotifyPointerLockChanged(isLocked);

    [JSExport]
    internal static void OnFocusChanged(bool hasFocus) =>
        _activeWindow?.NotifyFocusChanged(hasFocus);

    [JSExport]
    internal static void OnLocationChanged(string path) =>
        _activeNavigation?.NotifyLocationChanged(path);

    [JSExport]
    internal static void OnKey(string code, bool down)
    {
        KeyCode key = MapDomCode(code);
        if (key != KeyCode.None)
        {
            _activeInput?.OnDomKey(key, down);
        }
    }

    [JSExport]
    internal static void OnPointerButton(int domButton, bool down)
    {
        MouseButton? button = domButton switch
        {
            0 => MouseButton.Left,
            1 => MouseButton.Middle,
            2 => MouseButton.Right,
            _ => null
        };
        if (button is { } b)
        {
            _activeInput?.OnDomPointerButton(b, down);
        }
    }

    [JSExport]
    internal static void OnWheel(float deltaY) =>
        _activeInput?.OnDomWheel(deltaY);

    private static KeyCode MapDomCode(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return KeyCode.None;
        }

        if (code.Length == 4 && code.StartsWith("Key", StringComparison.Ordinal))
        {
            char c = code[3];
            if (c is >= 'A' and <= 'Z')
            {
                return (KeyCode)c;
            }
        }
        else if (code.Length == 6 && code.StartsWith("Digit", StringComparison.Ordinal))
        {
            char d = code[5];
            if (d is >= '0' and <= '9')
            {
                return (KeyCode)d;
            }
        }

        return code switch
        {
            "ArrowLeft" => KeyCode.Left,
            "ArrowUp" => KeyCode.Up,
            "ArrowRight" => KeyCode.Right,
            "ArrowDown" => KeyCode.Down,
            "Space" => KeyCode.Space,
            "Enter" or "NumpadEnter" => KeyCode.Enter,
            "Tab" => KeyCode.Tab,
            "Backspace" => KeyCode.Backspace,
            "Escape" => KeyCode.Escape,
            "ShiftLeft" or "ShiftRight" => KeyCode.Shift,
            "ControlLeft" or "ControlRight" => KeyCode.Control,
            "AltLeft" or "AltRight" => KeyCode.Alt,
            "Delete" => KeyCode.Delete,
            "Home" => KeyCode.Home,
            "End" => KeyCode.End,
            _ => KeyCode.None
        };
    }

    [JSExport]
    internal static void OnAccessibilitySettingsChanged(
        float dpiScale,
        float textScaleFactor,
        bool prefersReducedMotion,
        bool highContrast,
        int colorBlindFilterMode) =>
        _activeAccessibilitySettings?.Update(
            dpiScale,
            textScaleFactor,
            prefersReducedMotion,
            highContrast,
            colorBlindFilterMode);

    [JSExport]
    internal static void OnPointerMove(float x, float y, float movementX, float movementY) =>
        _activeInput?.OnDomPointerMove(x, y, movementX, movementY);

    [JSExport]
    internal static int OnDragEnter(float x, float y, string itemsJson) =>
        _activeWindow?.NotifyDragEnter(x, y, itemsJson) ?? (int)DropEffect.None;

    [JSExport]
    internal static int OnDragOver(float x, float y, string itemsJson) =>
        _activeWindow?.NotifyDragOver(x, y, itemsJson) ?? (int)DropEffect.None;

    [JSExport]
    internal static void OnDragLeave() => _activeWindow?.NotifyDragLeave();

    [JSExport]
    internal static void OnDropStart() => _activeWindow?.BeginDrop();

    [JSExport]
    internal static void OnDropFile(
        string name,
        string contentType,
        int length,
        [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] bytes) =>
        _activeWindow?.AddDropItem(name, contentType, length, bytes);

    [JSExport]
    internal static void OnDropComplete(float x, float y, int effect) => _activeWindow?.CompleteDrop(x, y, effect);

    [JSExport]
    internal static bool OnAccessibilityAction(string json) =>
        _activeAccessibilityTransport?.HandleAction(json) ?? false;

    [JSExport]
    internal static bool OnAccessibilityTextEdit(string json) =>
        _activeAccessibilityTransport?.HandleTextEdit(json) ?? false;
}
