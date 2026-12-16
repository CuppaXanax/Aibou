namespace Aibou.Drawing;

/// <summary>Stroke width, cap, join, and dash configuration.</summary>
public sealed class DrawingStrokeStyle
{
    private readonly float[] _dashes;
    /// <summary>Creates a stroke style.</summary>
    public DrawingStrokeStyle(float width = 1, DrawingLineCap lineCap = DrawingLineCap.Butt, DrawingLineJoin lineJoin = DrawingLineJoin.Miter, float miterLimit = 10, ReadOnlySpan<float> dashPattern = default, float dashOffset = 0)
    {
        Width = width;
        LineCap = lineCap;
        LineJoin = lineJoin;
        MiterLimit = miterLimit;
        _dashes = dashPattern.ToArray();
        DashOffset = dashOffset;
    }
    /// <summary>Gets stroke width.</summary>
    public float Width { get; }
    /// <summary>Gets endpoint cap.</summary>
    public DrawingLineCap LineCap { get; }
    /// <summary>Gets segment join.</summary>
    public DrawingLineJoin LineJoin { get; }
    /// <summary>Gets the maximum miter length ratio.</summary>
    public float MiterLimit { get; }
    /// <summary>Gets dash lengths.</summary>
    public ReadOnlyMemory<float> DashPattern => _dashes;
    /// <summary>Gets dash phase offset.</summary>
    public float DashOffset { get; }
}
