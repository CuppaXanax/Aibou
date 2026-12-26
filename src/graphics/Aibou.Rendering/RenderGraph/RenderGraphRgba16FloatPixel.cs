namespace Aibou.Rendering.RenderGraph;

/// <summary>One RGBA16F pixel returned without clamping or conversion.</summary>
public readonly struct RenderGraphRgba16FloatPixel
{
    /// <summary>Initializes one RGBA16F pixel.</summary>
    public RenderGraphRgba16FloatPixel(Half r, Half g, Half b, Half a)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Gets the red half-float channel.</summary>
    public Half R { get; }
    /// <summary>Gets the green half-float channel.</summary>
    public Half G { get; }
    /// <summary>Gets the blue half-float channel.</summary>
    public Half B { get; }
    /// <summary>Gets the alpha half-float channel.</summary>
    public Half A { get; }
}
