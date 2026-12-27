using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Describes the output and active render-space dimensions for a frame.</summary>
public readonly struct RenderPresentation
{
    /// <summary>Creates a presentation description.</summary>
    public RenderPresentation(uint outputWidth, uint outputHeight, uint renderWidth, uint renderHeight)
    {
        OutputWidth = outputWidth;
        OutputHeight = outputHeight;
        RenderWidth = renderWidth;
        RenderHeight = renderHeight;
    }

    /// <summary>Gets the output width.</summary>
    public uint OutputWidth { get; }
    /// <summary>Gets the output height.</summary>
    public uint OutputHeight { get; }
    /// <summary>Gets the render width.</summary>
    public uint RenderWidth { get; }
    /// <summary>Gets the render height.</summary>
    public uint RenderHeight { get; }
    /// <summary>Gets the output viewport.</summary>
    public RHIViewport OutputViewport => new(0, 0, OutputWidth, OutputHeight);
    /// <summary>Gets the active 3D viewport.</summary>
    public RHIViewport RenderViewport => new(0, 0, RenderWidth, RenderHeight);
    /// <summary>Gets the output aspect ratio.</summary>
    public float OutputAspectRatio => OutputHeight == 0 ? 0f : (float)OutputWidth / OutputHeight;
}
