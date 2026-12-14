namespace Aibou.Drawing;

/// <summary>A renderable or readable image surface.</summary>
public interface IDrawingTarget : IDrawingImage, IDisposable
{
    /// <summary>Gets the supported target operations.</summary>
    DrawingTargetCapabilities Capabilities { get; }
    /// <summary>Creates a canvas for recording or immediately issuing drawing operations.</summary>
    IDrawingCanvas CreateCanvas();
    /// <summary>Copies target pixels into caller-provided storage.</summary>
    bool TryReadPixels(Span<byte> destination, int rowStrideBytes);
}
