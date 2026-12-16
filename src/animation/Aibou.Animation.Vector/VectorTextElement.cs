using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>Text shaped once and rendered as a glyph run.</summary>
public sealed class VectorTextElement(DrawingGlyphRun glyphs, DrawingBrush paint, VectorTransform2D transform)
{
    private IReadOnlyList<VectorGlyphTransformTrack> _glyphTracks = Array.Empty<VectorGlyphTransformTrack>();

    /// <summary>The shaped glyph run.</summary>
    public DrawingGlyphRun Glyphs { get; } = glyphs ?? throw new ArgumentNullException(nameof(glyphs));
    /// <summary>The text paint.</summary>
    public DrawingBrush Paint { get; } = paint ?? throw new ArgumentNullException(nameof(paint));
    /// <summary>The local glyph origin.</summary>
    public VectorTransform2D Transform { get; } = transform;
    /// <summary>Name used to bind animation and rig tracks.</summary>
    public string? Name { get; init; }
    /// <summary>Optional rig bone name.</summary>
    public string? Bone { get; init; }
    /// <summary>Parallax depth; zero is fixed to the camera and one follows camera motion.</summary>
    public float ParallaxDepth { get; init; }
    /// <summary>Optional per-glyph transforms, copied into a read-only list during authoring.</summary>
    public IReadOnlyList<VectorGlyphTransformTrack> GlyphTracks
    {
        get => _glyphTracks;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _glyphTracks = Array.AsReadOnly(value.ToArray());
        }
    }
}
