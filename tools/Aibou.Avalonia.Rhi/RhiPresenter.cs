using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.RHI;
using Avalonia;
using Avalonia.Threading;

namespace Aibou.Avalonia.Rhi;

/// <summary>Renders into an RGBA8 target already bound for drawing. The command list is borrowed for this call.</summary>
public interface IRhiViewportSource
{
    void Draw(IRHICommandList commands, PixelSize size);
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
    private DrawingDisplayList? _composition;
    private bool _sampled;
    private bool _disposed;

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
    }

    internal void Update(PixelSize size, double scale, DrawingDisplayList? below, Rect destination, Rect visible,
        DrawingDisplayList above)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_device is not { } device || _drawing is not { } drawing || size.Width <= 0 || size.Height <= 0)
        {
            _composition = null;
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

        var viewport = PixelSize.FromSize(destination.Size, 1);
        if (_live is not null && (_live.Width != viewport.Width || _live.Height != viewport.Height))
        {
            device.WaitIdle();
            _live.Dispose();
            _live = null;
        }
        if (_live is null && visible.Width > 0 && visible.Height > 0)
        {
            var texture = device.CreateTexture(new RHITextureDesc((uint)viewport.Width, (uint)viewport.Height,
                RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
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
        _composition = list.DrawImage(_above, screen, screen).Build();
        Present(device, drawing, _composition);
    }

    /// <summary>Advances the embedded texture without invalidating Avalonia's layout or painting its controls.</summary>
    public bool Animate()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_composition is not null && _live is not null && _device is { } device && _drawing is { } drawing)
        {
            device.BeginFrame();
            Present(device, drawing, _composition);
            return true;
        }
        return false;
    }

    private void Present(IRHIDevice device, GpuDrawingDevice drawing, DrawingDisplayList composition)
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
        if (_live is { } live && _source is { } source)
        {
            if (_sampled)
            {
                commands.ResourceBarrier([RHIResourceBarrier.Transition(live.TextureHandle,
                    RHIResourceState.ShaderResource, RHIResourceState.RenderTarget)]);
            }
            commands.SetRenderTargets([live.TextureHandle]);
            commands.SetViewport(new RHIViewport(0, 0, live.Width, live.Height));
            commands.SetScissor(new RHIScissorRect(0, 0, live.Width, live.Height));
            source.Draw(commands, new(live.Width, live.Height));
            commands.ResourceBarrier([RHIResourceBarrier.Transition(live.TextureHandle,
                RHIResourceState.RenderTarget, RHIResourceState.ShaderResource)]);
            _sampled = true;
        }
        commands.ResourceBarrier([RHIResourceBarrier.Transition(back, RHIResourceState.Present, RHIResourceState.RenderTarget)]);
        device.Submit(commands);
        drawing.DrawDisplayList(target, composition);
        commands = device.AcquireCommandList();
        commands.ResourceBarrier([RHIResourceBarrier.Transition(back, RHIResourceState.RenderTarget, RHIResourceState.Present)]);
        device.Submit(commands);
        device.EndFrame();
        device.Present();
    }

    private void ReleaseTargets()
    {
        _composition = null;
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
        _device?.WaitIdle();
        ReleaseTargets();
        _drawing?.Dispose();
        _drawing = null;
        _device = null;
        _source = null;
    }
}
