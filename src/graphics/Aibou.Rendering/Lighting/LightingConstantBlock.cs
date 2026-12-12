using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Defines the per-frame constant buffer layout bound to root slot 8 (<c>b2, space0</c> in HLSL and <c>@group(0) @binding(4)</c> / <c>@binding(1)</c> in WGSL) for cascaded shadows, sky atmosphere, IBL, probe global illumination, and local lights.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 1712)]
internal struct LightingConstantBlock
{
    /// <summary>Transposed light-space view-projection matrices for cascades 0 through 3.</summary>
    public CascadeMatrixArray CascadeViewProj;

    /// <summary>View-space far split distances for cascades 0 through 3.</summary>
    public Vector4 CascadeSplits;

    /// <summary>World-space texel size (<c>2 * radius / resolution</c>) for each cascade.</summary>
    public Vector4 CascadeTexelWorldSize;

    /// <summary>Shadow atlas parameters: x=atlasSize, y=1/atlasSize, z=depthBias, w=normalBiasTexels.</summary>
    public Vector4 ShadowParams;

    /// <summary>Main camera forward direction in xyz, and cascade blend fraction in w.</summary>
    public Vector4 CameraForward;

    /// <summary>Irradiance-convolved L2 spherical harmonics coefficients for sky and ground lighting.</summary>
    public ShCoefficientArray SkySh9;

    /// <summary>Preetham Perez coefficient A for (Y, x, y).</summary>
    public Vector4 PerezA;

    /// <summary>Preetham Perez coefficient B for (Y, x, y).</summary>
    public Vector4 PerezB;

    /// <summary>Preetham Perez coefficient C for (Y, x, y).</summary>
    public Vector4 PerezC;

    /// <summary>Preetham Perez coefficient D for (Y, x, y).</summary>
    public Vector4 PerezD;

    /// <summary>Preetham Perez coefficient E for (Y, x, y).</summary>
    public Vector4 PerezE;

    /// <summary>Zenith luminance and chromaticity in xyz, and linear radiance scale in w.</summary>
    public Vector4 ZenithYxy;

    /// <summary>Unit vector pointing toward the sun in xyz, and cosine of the sun angular radius in w.</summary>
    public Vector4 SunToward;

    /// <summary>Linear diffuse ground radiance in rgb.</summary>
    public Vector4 GroundRadiance;

    /// <summary>Sky and GI parameters: x=IBL level count, y=IblIntensity, z=GiIntensity, w=SkyIntensity.</summary>
    public Vector4 SkyParams;

    /// <summary>Probe grid minimum corner in xyz and probe spacing in w.</summary>
    public Vector4 GiGridOrigin;

    /// <summary>Probe grid dimensions in xyz and inverse probe spacing in w.</summary>
    public Vector4 GiGridDims;

    /// <summary>Bindless texture indices and feature flags: x=ShadowMap, y=IblAtlas, z=GiProbes, w=Flags.</summary>
    public UInt4 TexIndices;

    /// <summary>Bindless RSM texture indices and size: x=RsmAlbedo, y=RsmNormal, z=RsmPosition, w=RsmSize.</summary>
    public UInt4 RsmTexIndices;

    /// <summary>Linear scene-depth copy (x) and hair-shadow mask (y) bindless indices; max value disables each.</summary>
    public UInt4 SceneDepthTex;

    /// <summary>Per-frame point and spot lights (16 × 64 bytes = 1,024 bytes).</summary>
    public LocalLightArray LocalLights;
}
