using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Materials;

/// <summary>
/// GPU-layout material parameter block occupying 32 DWORDs (128 bytes) inside the per-draw root constants.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct MaterialGpuParams
{
    /// <summary>
    /// RGBA base color multiplier.
    /// </summary>
    public Vector4 BaseColor;

    /// <summary>
    /// RGB premultiplied emissive radiance (<c>emissive * emissiveStrength</c>) and alpha cutout threshold in <c>W</c>.
    /// </summary>
    public Vector4 EmissiveCutoff;

    /// <summary>
    /// Packed surface scalars: <c>X</c> = metallic, <c>Y</c> = roughness, <c>Z</c> = normalScale, <c>W</c> = occlusionStrength.
    /// </summary>
    public Vector4 Surface;

    /// <summary>
    /// Packed stylized shading parameters: <c>X</c> = shadeShift, <c>Y</c> = toony, <c>Z</c> = rimPower, <c>W</c> = outlineWidth.
    /// </summary>
    public Vector4 Npr;

    /// <summary>
    /// RGB shade color and first custom scalar in <c>W</c>.
    /// </summary>
    public Vector4 ShadeColor;

    /// <summary>
    /// RGB rim color and second custom scalar in <c>W</c>.
    /// </summary>
    public Vector4 RimColor;

    /// <summary>
    /// Bindless texture index for the base color map, or <see cref="uint.MaxValue"/> when unbound.
    /// </summary>
    public uint BaseTex;

    /// <summary>
    /// Bindless texture index for the normal map, or <see cref="uint.MaxValue"/> when unbound.
    /// </summary>
    public uint NormalTex;

    /// <summary>
    /// Bindless texture index for the emissive map, or <see cref="uint.MaxValue"/> when unbound.
    /// </summary>
    public uint EmissiveTex;

    /// <summary>
    /// Bindless texture index for the metallic-roughness map, or <see cref="uint.MaxValue"/> when unbound.
    /// </summary>
    public uint MetalRoughTex;

    /// <summary>
    /// The bindless index of the toon ramp texture.
    /// </summary>
    public uint RampTex;

    /// <summary>
    /// The bindless index of the illustration lighting map.
    /// </summary>
    public uint IlmTex;

    /// <summary>
    /// The bindless index of the face SDF texture.
    /// </summary>
    public uint SdfFaceTex;

    /// <summary>
    /// The bindless index of the custom texture.
    /// </summary>
    public uint CustomTex0;

    /// <summary>
    /// Creates a default PBR parameter block with white base color and all textures unbound.
    /// </summary>
    /// <returns>The initialized <see cref="MaterialGpuParams"/>.</returns>
    public static MaterialGpuParams CreateDefault() => new()
    {
        BaseColor = Vector4.One,
        EmissiveCutoff = Vector4.Zero,
        Surface = new Vector4(0.0f, 0.8f, 1.0f, 1.0f),
        Npr = new Vector4(-0.1f, 0.85f, 3.0f, 0.0f),
        ShadeColor = new Vector4(0.65f, 0.58f, 0.72f, 0.0f),
        RimColor = new Vector4(0.9f, 0.95f, 1.0f, 0.0f),
        BaseTex = uint.MaxValue,
        NormalTex = uint.MaxValue,
        EmissiveTex = uint.MaxValue,
        MetalRoughTex = uint.MaxValue,
        RampTex = uint.MaxValue,
        IlmTex = uint.MaxValue,
        SdfFaceTex = uint.MaxValue,
        CustomTex0 = uint.MaxValue
    };
}
