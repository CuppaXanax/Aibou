using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.RHI;
using Avalonia;
using Avalonia.Threading;

namespace Aibou.Avalonia.Rhi;

/// <summary>Renders into an RGBA8 target in render-target state. The command list is borrowed for this call.</summary>
public interface IRhiViewportSource
{
    bool NeedsFrame { get; }
    void Draw(IRHICommandList commands, RHITextureHandle target, PixelSize size);
}

/// <summary>Owns the GPU layers for one window. All calls, including disposal, run on the UI thread.
/// The caller owns the RHI, shader compiler and viewport source and must outlive the presenter.</summary>
public sealed class RhiPresenter : IDisposable
{
    private readonly Dictionary<RHITextureHandle, GpuDrawingTarget> _buffers = [];
    private IRHIDevice? _device;
    private GpuDrawingDevice? _drawing;
    private IRhiViewportSource? _source;
    private PixelSize _size;
    private nint _handle;
    private GpuDrawingTarget? _below;
    private GpuDrawingTarget? _above;
    private GpuDrawingImage? _live;
    private DrawingDisplayList? _underlay;
    private DrawingDisplayList? _composition;
    private DrawingDisplayList? _overlay;
    private bool _sampled;
    private bool _disposed;
    internal GpuDrawingDevice Drawing => _drawing ?? throw new InvalidOperationException("No GPU attached.");
    internal void RenderOffscreen(GpuDrawingTarget target, DrawingDisplayList recording)
    {
        Dispatcher.UIThread.VerifyAccess();
        var device = _device ?? throw new InvalidOperationException("No GPU attached.");
        device.BeginFrame();
        Drawing.DrawDisplayList(target, recording);
        if (_composition is not null && device.HasSwapChain)
        {
            // Vulkan acquired a swapchain image at BeginFrame. Present the retained UI without
            // advancing feedback just because Avalonia requested a render-target bitmap.
            Present(device, Drawing, _composition, advance: false);
        }
        else
        {
            device.EndFrame();
        }
    }

    internal bool ReadPixels(GpuDrawingTarget target, Span<byte> pixels) =>
        _device is { } device && device.TryReadbackTexture2D(target.TextureHandle, pixels, out _, out _);
    public RHITextureHandle ViewportTexture => _live?.TextureHandle ?? default;
    public PixelSize ViewportSize => _live is { } live ? new(live.Width, live.Height) : default;
    /// <summary>Replays the retained UI and viewport to a readable RGBA texture on explicit capture only.</summary>
    public void SaveWindowPng(Stream destination)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_composition is null || _device is null || _drawing is null)
        {
            throw new InvalidOperationException("No window composition has been recorded.");
        }
        using var capture = _drawing.CreateTarget(_size.Width, _size.Height);
        _device.BeginFrame();
        Present(_device, _drawing, _composition, capture);
        byte[] data = new byte[checked(_size.Width * _size.Height * 4)];
        if (!capture.TryReadPixels(data, _size.Width * 4))
        {
            throw new InvalidOperationException("Window readback failed.");
        }
        Rendering.PngEncoder.WriteRgba(destination, (uint)_size.Width, (uint)_size.Height, data, true);
    }

    public void SaveViewportPng(Stream destination)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_live is not { } live || _device is null || !_sampled)
        {
            throw new InvalidOperationException("No viewport frame has been rendered.");
        }
        byte[] data = new byte[checked(live.Width * live.Height * 4)];
        if (!_device.TryReadbackTexture2D(live.TextureHandle, data, out uint width, out uint height))
        {
            throw new InvalidOperationException("Synchronous viewport capture is unavailable on this device.");
        }
        Rendering.PngEncoder.WriteRgba(destination, width, height, data, false);
    }
    public double ResolutionScale { get; set; } = 1;
    public bool IsLost { get; private set; }
    public long PresentedFrames { get; private set; }
    public event Action? DeviceLost;

    internal bool HandleLoss(Exception error)
    {
        if (!error.Message.Contains("device removed", StringComparison.OrdinalIgnoreCase) &&
            !error.Message.Contains("VkResult -4.", StringComparison.Ordinal) &&
            error.HResult is not (unchecked((int)0x887A0005) or unchecked((int)0x887A0007)))
        {
            return false;
        }
        Console.Error.WriteLine(error);
        NotifyDeviceLost();
        return true;
    }

    public void NotifyDeviceLost()
    {
        if (!IsLost && !_disposed)
        {
            IsLost = true;
            DeviceLost?.Invoke();
        }
    }

    public void Detach()
    {
        if (!IsLost)
        {
            _device?.WaitIdle();
        }
        ReleaseTargets();
        _size = default;
        _drawing?.Dispose();
        _drawing = null;
        _device = null;
        _source = null;
    }

    public void Attach(IRHIDevice device, IShaderCompiler compiler, nint windowHandle, IRhiViewportSource source)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_device is not null)
        {
            throw new InvalidOperationException("A window is already attached.");
        }
        // Two UI recordings plus one composition, for each of three in-flight frames.
        _drawing = new GpuDrawingDevice(device, compiler, uploadSlots: 3 * 3) { MsdfGenerator = DrawingMsdfGenerator.Generate };
        _device = device;
        _handle = windowHandle;
        _source = source;
        IsLost = false;
    }

    internal void Update(PixelSize size, double scale, DrawingDisplayList? below, Rect destination, Rect visible,
        DrawingDisplayList above)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (IsLost || _device is not { } device || _drawing is not { } drawing || size.Width <= 0 || size.Height <= 0)
        {
            _underlay = _composition = null;
            return;
        }
        if (size != _size)
        {
            device.WaitIdle();
            ReleaseTargets();
            if (device.HasSwapChain)
            {
                device.ResizeSwapChain((uint)size.Width, (uint)size.Height);
            }
            else
            {
                device.ConfigureSwapChain(_handle, (uint)size.Width, (uint)size.Height);
            }
            _size = size;
            Console.WriteLine($"{device.BackendName} {size} scale={scale}");
        }

        var viewport = PixelSize.FromSize(destination.Size, Math.Clamp(ResolutionScale, 0.125, 2));
        if (_live is not null && (_live.Width != viewport.Width || _live.Height != viewport.Height))
        {
            // Native backends retire destroyed textures against frame fences. A splitter drag
            // does not resize the swapchain and must not synchronize the whole device.
            _live.Dispose();
            _live = null;
        }
        if (_live is null && visible.Width > 0 && visible.Height > 0)
        {
            var texture = device.CreateTexture(new RHITextureDesc((uint)viewport.Width, (uint)viewport.Height,
                RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc,
                DebugName: "AvaloniaViewport"));
            _live = new GpuDrawingImage(device, texture, viewport.Width, viewport.Height, ownsTexture: true);
            _sampled = false;
        }

        var screen = new DrawingRect(0, 0, size.Width, size.Height);
        var list = new DrawingDisplayListBuilder().Clear(DrawingColor.Black);
        device.BeginFrame();
        if (below is not null)
        {
            _below ??= (GpuDrawingTarget)drawing.CreateTarget(size.Width, size.Height);
            drawing.DrawDisplayList(_below, below);
            list.DrawImage(_below, screen, screen);
            if (_live is not null)
            {
                list.Save().ClipRect(visible.Value())
                    .DrawImage(_live, new(0, 0, viewport.Width, viewport.Height), destination.Value()).Restore();
            }
        }
        _above ??= (GpuDrawingTarget)drawing.CreateTarget(size.Width, size.Height);
        drawing.DrawDisplayList(_above, above);
        _underlay = list.Build();
        _composition = Compose();
        Present(device, drawing, _composition);
    }

    /// <summary>Replaces a small, live annotation in device pixels without recording the
    /// Avalonia controls again. It sits below popups and other post-viewport controls.</summary>
    public void SetOverlay(DrawingDisplayList? overlay)
    {
        Dispatcher.UIThread.VerifyAccess();
        _overlay = overlay;
        if (_underlay is not null)
        {
            _composition = Compose();
        }
    }

    private DrawingDisplayList Compose()
    {
        var list = new DrawingDisplayListBuilder().DrawDisplayList(_underlay!);
        if (_overlay is not null)
        {
            list.DrawDisplayList(_overlay);
        }
        var screen = new DrawingRect(0, 0, _size.Width, _size.Height);
        return list.DrawImage(_above!, screen, screen).Build();
    }

    /// <summary>Advances the embedded texture without invalidating Avalonia's layout or painting its controls.</summary>
    public bool Animate()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!IsLost && _source is { NeedsFrame: true } && _composition is not null && _live is not null &&
            _device is { } device && _drawing is { } drawing)
        {
            try
            {
                device.BeginFrame();
                Present(device, drawing, _composition);
                return true;
            }
            catch (Exception error) when (HandleLoss(error))
            {
                return false;
            }
        }
        return false;
    }

    private void Present(IRHIDevice device, GpuDrawingDevice drawing, DrawingDisplayList composition,
        IDrawingTarget? capture = null, bool advance = true)
    {
        var back = device.GetBackBufferTexture();
        if (!_buffers.TryGetValue(back, out var target))
        {
            var format = device.BackBufferFormat switch
            {
                RHIFormat.R8G8B8A8_UNorm => DrawingPixelFormat.Rgba8Unorm,
                RHIFormat.B8G8R8A8_UNorm => DrawingPixelFormat.Bgra8Unorm,
                _ => throw new NotSupportedException($"Unsupported swapchain format: {device.BackBufferFormat}")
            };
            target = drawing.WrapTexture(back, _size.Width, _size.Height, format);
            _buffers.Add(back, target);
        }
        var commands = device.AcquireCommandList();
        if (_live is { } live && _source is { } source && (!_sampled || (advance && source.NeedsFrame)))
        {
            if (_sampled)
            {
                commands.ResourceBarrier([RHIResourceBarrier.Transition(live.TextureHandle,
                    RHIResourceState.ShaderResource, RHIResourceState.RenderTarget)]);
            }
            source.Draw(commands, live.TextureHandle, new(live.Width, live.Height));
            commands.ResourceBarrier([RHIResourceBarrier.Transition(live.TextureHandle,
                RHIResourceState.RenderTarget, RHIResourceState.ShaderResource)]);
            _sampled = true;
        }
        commands.ResourceBarrier([RHIResourceBarrier.Transition(back, RHIResourceState.Present, RHIResourceState.RenderTarget)]);
        device.Submit(commands);
        drawing.DrawDisplayList(target, composition);
        if (capture is not null)
        {
            drawing.DrawDisplayList(capture, composition);
        }
        commands = device.AcquireCommandList();
        commands.ResourceBarrier([RHIResourceBarrier.Transition(back, RHIResourceState.RenderTarget, RHIResourceState.Present)]);
        device.Submit(commands);
        device.EndFrame();
        device.Present();
        PresentedFrames++;
    }

    private void ReleaseTargets()
    {
        _underlay = _composition = null;
        foreach (var buffer in _buffers.Values)
        {
            buffer.Dispose();
        }
        _buffers.Clear();
        _live?.Dispose();
        _below?.Dispose();
        _above?.Dispose();
        _live = null;
        _below = null;
        _above = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Detach();
    }
}
