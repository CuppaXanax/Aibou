using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Metadata for one four-connected non-ink region.</summary>
public readonly struct VectorInkRegion
{
    internal VectorInkRegion(int id, int pixelCount, DrawingRect bounds, bool isEnclosed)
    {
        Id = id;
        PixelCount = pixelCount;
        Bounds = bounds;
        IsEnclosed = isEnclosed;
    }

    /// <summary>Gets the positive label used in <see cref="VectorInkRegionMap.Labels"/>.</summary>
    public int Id { get; }
    /// <summary>Gets the number of pixels in the region.</summary>
    public int PixelCount { get; }
    /// <summary>Gets pixel-edge bounds in top-left coordinates.</summary>
    public DrawingRect Bounds { get; }
    /// <summary>Gets whether the region does not touch any image edge.</summary>
    public bool IsEnclosed { get; }
}
