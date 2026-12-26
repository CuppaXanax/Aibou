using System.Runtime.InteropServices;

namespace Aibou.Rendering.Passes;

/// <summary>Sixteen-DWORD payload for thin-lens HDR bokeh depth of field.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DepthOfFieldRootConstants
{
    /// <summary>HDR color texture bindless index.</summary>
    public uint ColorTextureIndex;
    /// <summary>Linear normal-depth texture bindless index.</summary>
    public uint DepthTextureIndex;
    /// <summary>Focus plane distance in world units.</summary>
    public float FocusDistance;
    /// <summary>Focal range half-width in world units.</summary>
    public float FocalRange;
    /// <summary>Maximum bokeh disk radius in pixels.</summary>
    public float MaxBlurRadius;
    /// <summary>Reciprocal output width.</summary>
    public float InvWidth;
    /// <summary>Reciprocal output height.</summary>
    public float InvHeight;
    /// <summary>Highlight emphasis in the bokeh gather.</summary>
    public float BokehIntensity;
    /// <summary>Luminance threshold for bokeh highlight emphasis.</summary>
    public float BokehThreshold;
    /// <summary>Horizontal-to-vertical aperture aspect ratio.</summary>
    public float BokehAnamorphicRatio;
    /// <summary>Aperture rotation in radians.</summary>
    public float BokehRotationRadians;
    /// <summary>Polygon blade count; zero produces a circular aperture.</summary>
    public uint BokehBladeCount;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding0;
    /// <summary>Uniform alignment padding.</summary>
    public float Padding1;
    /// <summary>Uniform layout padding.</summary>
    public float Padding2;
    /// <summary>Uniform layout padding.</summary>
    public float Padding3;
}
