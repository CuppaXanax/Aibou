namespace Aibou.Animation.Vector;

/// <summary>Transform animation for one positioned glyph in a shaped text element.</summary>
public sealed class VectorGlyphTransformTrack
{
    private readonly VectorTransformTrack _track;

    /// <summary>Creates a validated glyph-index binding and transform track.</summary>
    public VectorGlyphTransformTrack(int glyphIndex, ReadOnlySpan<VectorTransformKeyframe> keyframes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(glyphIndex);
        GlyphIndex = glyphIndex;
        _track = new VectorTransformTrack("glyph", keyframes);
    }

    /// <summary>Zero-based index into the shaped glyph run.</summary>
    public int GlyphIndex { get; }

    /// <summary>Samples the glyph's local transform without allocating.</summary>
    public VectorTransform2D Sample(float time) => _track.Sample(time);
}
