namespace Aibou.Drawing;

/// <summary>Device-independent factory for drawing resources and targets.</summary>
public interface IDrawingDevice : IDisposable
{
    /// <summary>Creates a target with the requested dimensions and format.</summary>
    IDrawingTarget CreateTarget(int width, int height, DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied);
    /// <summary>Creates an image initialized from optional pixel data.</summary>
    IDrawingImage CreateImage(int width, int height, DrawingPixelFormat format, DrawingAlphaMode alphaMode, ReadOnlySpan<byte> pixels = default, int rowStrideBytes = 0);
    /// <summary>Starts drawing into a target created by this device.</summary>
    IDrawingCanvas BeginDraw(IDrawingTarget target);
}
