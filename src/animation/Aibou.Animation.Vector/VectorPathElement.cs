using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>A vector path rendered with a fill and optional stroke.</summary>
public sealed class VectorPathElement(DrawingPath path, DrawingBrush fill, VectorTransform2D transform)
{
    /// <summary>The immutable drawing path.</summary>
    public DrawingPath Path { get; } = path ?? throw new ArgumentNullException(nameof(path));
    /// <summary>The fill paint.</summary>
    public DrawingBrush Fill { get; } = fill ?? throw new ArgumentNullException(nameof(fill));
    /// <summary>The local transform.</summary>
    public VectorTransform2D Transform { get; } = transform;
    /// <summary>Optional stroke paint.</summary>
    public DrawingBrush? Stroke { get; init; }
    /// <summary>Optional stroke style.</summary>
    public DrawingStrokeStyle StrokeStyle { get; init; } = new();
    /// <summary>Name used to bind animation and rig tracks.</summary>
    public string? Name { get; init; }
    /// <summary>Optional rig bone name.</summary>
    public string? Bone { get; init; }
    /// <summary>Parallax depth; zero is fixed to the camera and one follows camera motion.</summary>
    public float ParallaxDepth { get; init; }
    /// <summary>Optional path morph sampled at draw time.</summary>
    public VectorPathMorph? Morph { get; init; }
    /// <summary>Optional animated normalized trim range prepared at the symbol's frame rate.</summary>
    public VectorPathTrimTrack? TrimTrack { get; init; }
    /// <summary>Optional animated dash phase prepared at the symbol's frame rate.</summary>
    public VectorDashOffsetTrack? DashOffsetTrack { get; init; }

    internal Matrix3x2? PreparedMatrix { get; init; }

    /// <summary>Returns a copy with the source path trimmed at authoring time.</summary>
    public VectorPathElement Trim(float start, float end, float offset = 0) =>
        new(VectorPathTrim.Apply(Path, start, end, offset), Fill, Transform)
        {
            Stroke = Stroke,
            StrokeStyle = StrokeStyle,
            Name = Name,
            Bone = Bone,
            ParallaxDepth = ParallaxDepth,
            TrimTrack = TrimTrack,
            DashOffsetTrack = DashOffsetTrack
        };
}
