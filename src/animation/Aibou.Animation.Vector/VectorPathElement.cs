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
}

