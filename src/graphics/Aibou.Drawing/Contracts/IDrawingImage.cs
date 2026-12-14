namespace Aibou.Drawing;

/// <summary>Read-only image resource usable by drawing operations.</summary>
public interface IDrawingImage : IDisposable
{
    /// <summary>Gets image width in pixels.</summary>
    int Width { get; }
    /// <summary>Gets image height in pixels.</summary>
    int Height { get; }
    /// <summary>Gets the pixel layout.</summary>
    DrawingPixelFormat PixelFormat { get; }
    /// <summary>Gets alpha storage mode.</summary>
    DrawingAlphaMode AlphaMode { get; }
}
