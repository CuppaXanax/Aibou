namespace Aibou.Animation.Vector;

/// <summary>Drawing exposure. Select at most one path, child or raster; none means blank.</summary>
public sealed class VectorCel : VectorFrameKey
{
    /// <summary>SVG path data supported by VectorSvgImporter.</summary>
    public string? Path { get; init; }
    /// <summary>Nested symbol identifier, e.g. a mouth or eye.</summary>
    public string? Symbol { get; init; }
    /// <summary>Borrowed raster asset ID.</summary>
    public string? Image { get; init; }
    /// <summary>Phoneme or mouth-shape label on a facial exposure track.</summary>
    public string? Viseme { get; init; }
    /// <summary>Solid sRGB #RRGGBB or none.</summary>
    public string Fill { get; init; } = "#000000";
    /// <summary>Optional second color for a two-stop linear gradient.</summary>
    public string? GradientEnd { get; init; }
    /// <summary>Gradient endpoints [x0,y0,x1,y1].</summary>
    public float[]? Gradient { get; init; }
    /// <summary>Stroke sRGB #RRGGBB or none.</summary>
    public string Stroke { get; init; } = "none";
    /// <summary>Stroke width in logical pixels.</summary>
    public float StrokeWidth { get; init; } = 1;
    /// <summary>Interpolate path and paint to the next key instead of holding.</summary>
    public bool Tween { get; init; }
    /// <summary>Optional destination point index for each source point.</summary>
    public int[]? Correspondence { get; init; }
    /// <summary>Optional number of arc-length samples for normalizing a pair of outlines.</summary>
    public int Normalize { get; init; }
}
