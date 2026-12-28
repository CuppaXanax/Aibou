using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aibou.Platform.Web;

/// <summary>
/// Represents an HTML canvas presentation surface for browser WebAssembly and VS Code Webview Custom Editor hosts.
/// </summary>
public sealed class WebCanvasWindow : IWindow, IDropTargetHost
{
    private readonly WebInputState _input;
    private bool _resizePending;
    private uint _pendingWidth;
    private uint _pendingHeight;
    private CursorMode _cursorMode = CursorMode.Normal;
    private PlatformCursor _cursor = PlatformCursor.Default;
    private readonly ConcurrentQueue<(Vector2 Position, DropEffect Effect, MemoryDataOffer Offer)> _pendingDrops = new();
    private List<IDataItem>? _receivingItems;
    private IDropTarget? _dropTarget;

    /// <inheritdoc />
    public IDropTarget? DropTarget
    {
        get => _dropTarget;
        set => _dropTarget = value;
    }

    /// <summary>Gets the canvas element ID.</summary>
    public string CanvasElementId { get; }
    /// <summary>Gets the native handle.</summary>
    public nint NativeHandle => nint.Zero;
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; private set; }
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; private set; }
    /// <summary>Gets or sets the DPI scale.</summary>
    public float DpiScale { get; private set; } = 1.0f;
    /// <summary>Gets or sets the is closing.</summary>
    public bool IsClosing { get; private set; }
    /// <summary>Gets or sets the is cursor captured.</summary>
    public bool IsCursorCaptured { get; private set; }
    /// <summary>Gets or sets the has focus.</summary>
    public bool HasFocus { get; private set; } = true;

    /// <summary>The cursor mode.</summary>
    public CursorMode CursorMode
    {
        get => _cursorMode;
        set
        {
            if (_cursorMode == value)
            {
                return;
            }

            _cursorMode = value;
            if (OperatingSystem.IsBrowser() && WebPlatformInterop.IsActive(this))
            {
                WebPlatformInterop.SetCursorMode(CanvasElementId, (int)value);
            }
            if (value != CursorMode.Captured && IsCursorCaptured)
            {
                NotifyPointerLockChanged(false);
            }
        }
    }

    /// <summary>Gets or sets the requested CSS cursor shape.</summary>
    public PlatformCursor Cursor
    {
        get => _cursor;
        set
        {
            _cursor = value;
            if (OperatingSystem.IsBrowser() && WebPlatformInterop.IsActive(this))
            {
                WebPlatformInterop.SetPlatformCursor(CanvasElementId, PlatformCursorCss.ToCssValue(value));
            }
        }
    }

    /// <summary>Initializes a new instance of <see cref="WebCanvasWindow"/>.</summary>
    public WebCanvasWindow(WindowOptions options, WebInputState input, string canvasElementId = "aibou-canvas")
    {
        _input = input;
        CanvasElementId = canvasElementId;
        Width = options.Width;
        Height = options.Height;
    }

    /// <summary>Updates the canvas dimensions after a browser resize notification.</summary>
    public void NotifyDomResize(uint width, uint height, float devicePixelRatio = 1.0f)
    {
        if (devicePixelRatio > 0f)
        {
            DpiScale = devicePixelRatio;
        }

        if (width > 0 && height > 0 && (width != Width || height != Height))
        {
            _pendingWidth = width;
            _pendingHeight = height;
            _resizePending = true;
        }
    }

    /// <summary>Updates pointer-lock state after a browser notification.</summary>
    public void NotifyPointerLockChanged(bool isLocked)
    {
        IsCursorCaptured = isLocked;
        _input.SetCursorCaptured(isLocked);
    }

    /// <summary>Updates window focus state and clears transient input when focus is lost.</summary>
    public void NotifyFocusChanged(bool hasFocus)
    {
        HasFocus = hasFocus;
        if (!hasFocus)
        {
            IsCursorCaptured = false;
            _input.SetCursorCaptured(false);
            _input.ClearInputState();
        }
    }

    /// <summary>Requests that the host close this window.</summary>
    public void RequestClose() => IsClosing = true;

    internal int NotifyDragEnter(float x, float y, string itemsJson)
    {
        if (DropTarget is null)
        {
            return (int)DropEffect.None;
        }
        using var offer = CreateDragOffer(itemsJson);
        return (int)DropTarget.OnDragEnter(new Vector2(x, y), offer);
    }

    internal int NotifyDragEnter(float x, float y) => NotifyDragEnter(x, y, "[]");

    internal int NotifyDragOver(float x, float y, string itemsJson)
    {
        if (DropTarget is null)
        {
            return (int)DropEffect.None;
        }
        using var offer = CreateDragOffer(itemsJson);
        return (int)DropTarget.OnDragOver(new Vector2(x, y), offer);
    }

    internal int NotifyDragOver(float x, float y) => NotifyDragOver(x, y, "[]");

    private static MemoryDataOffer CreateDragOffer(string itemsJson)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(itemsJson);
            var items = new List<IDataItem>();
            foreach (System.Text.Json.JsonElement item in document.RootElement.EnumerateArray())
            {
                string? name = item.TryGetProperty("name", out var nameValue) ? nameValue.GetString() : null;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }
                string type = item.TryGetProperty("type", out var typeValue) ? typeValue.GetString() ?? "application/octet-stream" : "application/octet-stream";
                long? length = item.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out long size) ? size : null;
                items.Add(new StreamDataItem(name, type, length,
                    _ => ValueTask.FromException<Stream>(new InvalidOperationException("Drag metadata has no content stream."))));
            }
            return new MemoryDataOffer(items);
        }
        catch (System.Text.Json.JsonException)
        {
            return new MemoryDataOffer();
        }
    }

    internal void NotifyDragLeave() => DropTarget?.OnDragLeave();

    internal void BeginDrop() => _receivingItems = [];

    internal void AddDropItem(string name, string contentType, int length, byte[] bytes)
    {
        _receivingItems?.Add(new StreamDataItem(
            name,
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            Math.Max(length, bytes.Length),
            _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false))));
    }

    internal void AddDropItem(string name, string contentType, byte[] bytes) =>
        AddDropItem(name, contentType, bytes.Length, bytes);

    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of the offer transfers to the pending-drop queue, which disposes it after dispatch.")]
    internal void CompleteDrop(float x, float y, int effect)
    {
        List<IDataItem>? items = _receivingItems;
        _receivingItems = null;
        if (items is null || items.Count == 0)
        {
            return;
        }
        var formats = new[] { new KeyValuePair<string, ReadOnlyMemory<byte>>("Files", ReadOnlyMemory<byte>.Empty) };
        DropEffect acceptedEffect = Enum.IsDefined(typeof(DropEffect), effect) ? (DropEffect)effect : DropEffect.None;
        _pendingDrops.Enqueue((new Vector2(x, y), acceptedEffect, new MemoryDataOffer(items, formats)));
    }

    /// <summary>Processes pending window-system events and updates input state.</summary>
    public bool PumpEvents()
    {
        _input.AdvanceFrame();
        while (_pendingDrops.TryDequeue(out var drop))
        {
            using (drop.Offer)
            {
                IDropTarget? target = DropTarget;
                if (target is not null && drop.Effect != DropEffect.None)
                {
                    target.OnDrop(drop.Position, drop.Offer);
                }
            }
        }
        return !IsClosing;
    }

    /// <summary>Attempts to consume resize.</summary>
    public bool TryConsumeResize(out uint width, out uint height)
    {
        if (_resizePending)
        {
            _resizePending = false;
            Width = _pendingWidth;
            Height = _pendingHeight;
            width = Width;
            height = Height;
            return true;
        }
        width = Width;
        height = Height;
        return false;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        IsClosing = true;
        if (OperatingSystem.IsBrowser())
        {
            WebPlatformInterop.Release(this);
        }
        while (_pendingDrops.TryDequeue(out var drop))
        {
            drop.Offer.Dispose();
        }
    }
}
