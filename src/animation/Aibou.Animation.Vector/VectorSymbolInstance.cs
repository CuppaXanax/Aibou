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
    /// <summary>Child timeline relationship, defaulting to the shared absolute timebase.</summary>
    public VectorNestedPlaybackMode PlaybackMode { get; init; }
    /// <summary>Playback speed for independent time; must be positive.</summary>
    public float PlaybackSpeed { get; init; } = 1;
    /// <summary>Local child-clock offset in seconds.</summary>
    public float TimeOffsetSeconds { get; init; }
    /// <summary>Optional rectangular clipping mask applied around this child symbol.</summary>
    public DrawingRect? ClipRect { get; init; }
    /// <summary>Optional path clipping mask applied around this child symbol.</summary>
    public DrawingPath? ClipPath { get; init; }
}
