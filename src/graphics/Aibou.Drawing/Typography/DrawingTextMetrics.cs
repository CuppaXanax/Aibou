namespace Aibou.Drawing;

/// <summary>Measured text dimensions and baseline metrics.</summary>
public readonly struct DrawingTextMetrics(float width, float height, float baseline, int lineCount)
{
    /// <summary>Gets measured width.</summary>
    public readonly float Width = width;
    /// <summary>Gets measured height.</summary>
    public readonly float Height = height;
    /// <summary>Gets baseline offset.</summary>
    public readonly float Baseline = baseline;
    /// <summary>Gets line count.</summary>
    public readonly int LineCount = lineCount;
}
