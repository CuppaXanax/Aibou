using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering;

/// <summary>Optional t4 payload. The first 12 float4 lanes occupy the matrix columns
/// and material slots of a base record. See the matching BindingsModule accessors.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ObjectExtraBlock
{
    /// <summary>Per-object head-bone forward direction.</summary>
    public Vector4 HeadForward;

    /// <summary>Per-object head-bone right direction.</summary>
    public Vector4 HeadRight;

    /// <summary>Dedicated hair highlight RGB and outline lighting mix.</summary>
    public Vector4 HairSpecColor;

    /// <summary>Explicit outline RGB and enabled marker.</summary>
    public Vector4 OutlineColor;

    /// <summary>Per-character normalized SDF face light direction; zero uses sunlight.</summary>
    public Vector4 FaceLightDirection;

    /// <summary>Art-directed depth-rim normal offset and depth threshold in XY, hair shadow offset and strength in ZW.</summary>
    public Vector4 DepthRimParams;

    /// <summary>Maximum hair-shadow depth, eye-overlay opacity, eye occlusion bias, and minimum outline width in pixels.</summary>
    public Vector4 HairOverlayParams;

    /// <summary>Toon subsurface scatter color in XYZ and band strength in W.</summary>
    public Vector4 ToonSubsurfaceColor;

    /// <summary>Toon subsurface thickness, wrap, transmission strength, and transmission focus.</summary>
    public Vector4 ToonSubsurfaceParams;

    /// <summary>Toon diffusion radii in millimetres in XYZ and profile falloff in W.</summary>
    public Vector4 ToonSubsurfaceProfile;

    /// <summary>Toon unlit exposure and shade amount in XY, transmission entry depth and distortion in ZW.</summary>
    public Vector4 ToonShadingParams;

    public uint ShadowTint;
}
