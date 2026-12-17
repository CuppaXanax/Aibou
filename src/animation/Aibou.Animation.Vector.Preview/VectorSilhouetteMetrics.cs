using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Alpha-derived silhouette statistics in pixel units.</summary>
public sealed class VectorSilhouetteMetrics(
    int foregroundPixels,
    double coverage,
    Vector2? centroid,
    DrawingRect? bounds,
    int perimeterPixels)
{
    /// <summary>Gets the number of pixels with alpha at or above the selected threshold.</summary>
    public int ForegroundPixels { get; } = foregroundPixels;
    /// <summary>Gets the foreground fraction of the full image.</summary>
    public double Coverage { get; } = coverage;
    /// <summary>Gets the center-of-pixel centroid, or null for an empty silhouette.</summary>
    public Vector2? Centroid { get; } = centroid;
    /// <summary>Gets integer-aligned pixel bounds, or null for an empty silhouette.</summary>
    public DrawingRect? Bounds { get; } = bounds;
    /// <summary>Gets the four-neighbor perimeter edge count.</summary>
    public int PerimeterPixels { get; } = perimeterPixels;
}
