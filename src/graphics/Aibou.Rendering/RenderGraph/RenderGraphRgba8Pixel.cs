namespace Aibou.Rendering.RenderGraph;

/// <summary>One RGBA8 pixel returned by a texture inspection.</summary>
public readonly struct RenderGraphRgba8Pixel
{
    /// <summary>Initializes one RGBA8 pixel.</summary>
    public RenderGraphRgba8Pixel(byte r, byte g, byte b, byte a)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// <summary>Gets the red component.</summary>
    public byte R { get; }
    /// <summary>Gets the green component.</summary>
    public byte G { get; }
    /// <summary>Gets the blue component.</summary>
    public byte B { get; }
    /// <summary>Gets the alpha component.</summary>
    public byte A { get; }
}
