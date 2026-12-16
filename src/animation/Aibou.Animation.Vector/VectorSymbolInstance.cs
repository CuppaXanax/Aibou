using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>An instance of another symbol in a symbol display list.</summary>
public sealed class VectorSymbolInstance(VectorSymbol symbol, VectorTransform2D transform)
{
    /// <summary>The referenced symbol.</summary>
    public VectorSymbol Symbol { get; } = symbol ?? throw new ArgumentNullException(nameof(symbol));
    /// <summary>The local transform.</summary>
    public VectorTransform2D Transform { get; } = transform;
    /// <summary>Name used to bind animation and rig tracks.</summary>
    public string? Name { get; init; }
    /// <summary>Optional rig bone name.</summary>
    public string? Bone { get; init; }
    /// <summary>Parallax depth; zero is fixed to the camera and one follows camera motion.</summary>
    public float ParallaxDepth { get; init; }
}

