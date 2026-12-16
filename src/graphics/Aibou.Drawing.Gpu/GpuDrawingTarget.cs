using Aibou.Rhi;

namespace Aibou.Drawing.Gpu;

/// <summary>A GPU drawing target backed by an RHI texture.</summary>
public sealed class GpuDrawingTarget : IDrawingTarget
{
    private readonly GpuDrawingDevice _owner;
    private bool _disposed;

    internal GpuDrawingTarget(GpuDrawingDevice owner, RhiTextureHandle texture, int width, int height, bool ownsTexture,
        DrawingPixelFormat pixelFormat, DrawingAlphaMode alphaMode)
    {
        _owner = owner;
        TextureHandle = texture;
        Width = width;
        Height = height;
        OwnsTexture = ownsTexture;
        PixelFormat = pixelFormat;
        AlphaMode = alphaMode;
        CurrentState = RhiResourceState.RenderTarget;
    }

    /// <summary>Gets the underlying texture handle.</summary>
    public RhiTextureHandle TextureHandle { get; }
    /// <summary>Gets whether this target destroys its texture on disposal.</summary>
    public bool OwnsTexture { get; }
    /// <inheritdoc />
    public int Width { get; }
    /// <inheritdoc />
    public int Height { get; }
    /// <inheritdoc />
    public DrawingPixelFormat PixelFormat { get; }
    /// <inheritdoc />
    public DrawingAlphaMode AlphaMode { get; }
    internal RhiResourceState CurrentState { get; set; }
    /// <inheritdoc />
    public DrawingTargetCapabilities Capabilities => DrawingTargetCapabilities.GpuRender |
        DrawingTargetCapabilities.GpuSample | DrawingTargetCapabilities.Readback | DrawingTargetCapabilities.RegionUpdate;

    /// <inheritdoc />
    public IDrawingCanvas CreateCanvas() => _owner.BeginDraw(this);

    /// <inheritdoc />
    public bool TryReadPixels(Span<byte> destination, int rowStrideBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int bytesPerPixel = PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4;
        int tightStride = checked(Width * bytesPerPixel);
        if (rowStrideBytes < tightStride || destination.Length < checked(rowStrideBytes * Height))
        {
            return false;
        }

        if (CurrentState != RhiResourceState.RenderTarget)
        {
            IRhiCommandList commands = _owner.Device.AcquireCommandList(RhiQueueType.Graphics);
            Span<RhiResourceBarrier> barriers =
                [RhiResourceBarrier.Transition(TextureHandle, CurrentState, RhiResourceState.RenderTarget)];
            commands.ResourceBarrier(barriers);
            _owner.Device.Submit(commands);
            CurrentState = RhiResourceState.RenderTarget;
        }
        int tightSize = checked(tightStride * Height);
        if (rowStrideBytes == tightStride)
        {
            return _owner.Device.TryReadbackTexture2D(TextureHandle, destination[..tightSize], out _, out _);
        }

        Span<byte> tight = tightSize <= 4096 ? stackalloc byte[tightSize] : new byte[tightSize];
        if (!_owner.Device.TryReadbackTexture2D(TextureHandle, tight, out uint width, out uint height) ||
            width != (uint)Width || height != (uint)Height)
        {
            return false;
        }

        for (int row = 0; row < Height; row++)
        {
            tight.Slice(row * tightStride, tightStride).CopyTo(destination.Slice(row * rowStrideBytes, tightStride));
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (OwnsTexture)
        {
            _owner.Device.DestroyTexture(TextureHandle);
        }
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
