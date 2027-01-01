namespace Aibou.Core.Hosting;

/// <summary>Describes a captured frame.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="DroppedDraws">Draws the renderer skipped in this frame. A nonzero value means the image is incomplete.</param>
public readonly record struct SessionFrameInfo(int Width, int Height, int DroppedDraws);
