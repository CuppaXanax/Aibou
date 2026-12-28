using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>
/// Shared per-triangle geometry and character material packing for GPU Reference (<see cref="GpuPathIntegrator"/>)
/// and dynamic GPU path tracing (<c>DynamicLightingGpuResources</c>).
/// Triangles take nine <see cref="Vector4"/> values and reference a table of eight-vector materials, which hold
/// the compact character BSDF payload and texture indices.
/// </summary>
internal static class PathTrianglePacking
{
    private const uint KindMask = 0xFu;
    private const int BlendShift = 4;
    private const int PrimaryRoughnessShift = 12;
    private const int SecondaryRoughnessShift = 20;
    private const int Channel1Shift = 8;
    private const int Channel2Shift = 16;
    private const int Channel3Shift = 24;
    private const float MaxStrengthRange = 2f;
    private const float MaxSkinRadiusMm = 8f;
    private const float MaxSkinThicknessMeters = 0.2f;
    private const float CuticleShiftOffset = 0.35f;
    private const float CuticleShiftSpan = 0.70f;

    /// <summary>The first material index that no longer fits exactly in a float next to its flags.</summary>
    internal const int MaterialIndexLimit = 1 << (24 - PathSurfaceModule.MaterialIndexShift);

    /// <summary>Writes one triangle: positions, normals, texture coordinates, vertex colors and its material index.</summary>
    internal static void PackTriangle(Span<Vector4> data, in RayTriangle triangle, int materialIndex, bool needsCoverage)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(materialIndex, MaterialIndexLimit);
        uint header = (uint)materialIndex << PathSurfaceModule.MaterialIndexShift
            | (triangle.Surface.TwoSided ? PathSurfaceModule.TwoSidedFlag : 0u)
            | (needsCoverage ? PathSurfaceModule.CoverageFlag : 0u)
            | (triangle.Surface.Blended ? PathSurfaceModule.BlendFlag : 0u);
        data[0] = new Vector4(triangle.A.Position, header);
        data[1] = new Vector4(triangle.B.Position, triangle.A.TexCoord.X);
        data[2] = new Vector4(triangle.C.Position, triangle.A.TexCoord.Y);
        data[3] = new Vector4(triangle.A.Normal, triangle.B.TexCoord.X);
        data[4] = new Vector4(triangle.B.Normal, triangle.B.TexCoord.Y);
        data[5] = new Vector4(triangle.C.Normal, triangle.C.TexCoord.X);
        data[6] = new Vector4(Color(triangle.A), triangle.C.TexCoord.Y);
        data[7] = new Vector4(Color(triangle.B), 0f);
        data[8] = new Vector4(Color(triangle.C), PathSurface.PackTangent(in triangle));

        static Vector3 Color(in RayVertex vertex) => new(vertex.Color.X, vertex.Color.Y, vertex.Color.Z);
    }

    /// <summary>Writes one material table entry.</summary>
    /// <param name="data">Eight vectors.</param>
    /// <param name="entry">The material and its coverage.</param>
    /// <param name="textures">Bindless indices plus one for base, normal, metal-rough and emissive; zero means none.</param>
    internal static void PackMaterial(Span<Vector4> data, in PathMaterialEntry entry, Vector4 textures)
    {
        PathMaterial material = entry.Material;
        Float4 packedCharacter = PackCharacterData(material.CharacterSurface);
        float indirectScale = material.CharacterSurface is { } desc
            ? Math.Clamp(desc.IndirectScale, 0f, 4f)
            : 1f;

        uint model = (uint)material.Model | (entry.Approximate ? PathSurfaceModule.ApproximateFlag : 0u);
        data[0] = new Vector4(material.BaseColor, entry.Alpha);
        data[1] = new Vector4(material.Emission, entry.AlphaCutoff);
        data[2] = new Vector4(material.Metallic, material.Roughness, material.NormalScale, model);
        data[3] = new Vector4(packedCharacter.x, packedCharacter.y, packedCharacter.z, packedCharacter.w);
        data[4] = textures;
        data[5] = material.Transmission > 0f
            ? new Vector4(material.Absorption, indirectScale)
            : new Vector4(material.ShadeColor, indirectScale);
        data[6] = material.Transmission > 0f
            ? new Vector4(material.Transmission, material.IndexOfRefraction, entry.LightLinkMask, 0f)
            : new Vector4(material.ShadeShift, material.Toony, entry.LightLinkMask, 0f);
        data[7] = new Vector4(material.RimColor, material.RimPower);
    }

    internal static Float4 PackCharacterData(CharacterSurfaceTransportDescriptor? descriptor)
    {
        if (descriptor is not { } desc ||
            desc.Kind == CharacterSurfaceKind.Standard ||
            desc.BlendWeight <= 0f)
        {
            return new Float4(0f);
        }

        uint header = ((uint)desc.Kind & KindMask)
            | (PackUnorm8(desc.BlendWeight) << BlendShift)
            | (PackUnorm8(desc.PrimaryRoughness) << PrimaryRoughnessShift)
            | (PackUnorm8(desc.SecondaryRoughness) << SecondaryRoughnessShift);

        if (desc.Kind == CharacterSurfaceKind.Layered)
        {
            // The base roughness already lives in the material table. Reuse the two header roughness
            // fields for tangent rotation and film thickness; quantize optical depth after integration.
            var p = desc.PhysicalProfile.Sanitized();
            header = (header & 0xfffu)
                | ((uint)(127 + MathF.Round(MathF.IEEERemainder(p.Rotation, MathF.PI) * (254f / MathF.PI))) << 12)
                | ((uint)MathF.Round(Math.Clamp(desc.FilmNm, 0f, 2000f) * 2f) << 20);
            Vector3 depth = p.Absorption * desc.ThicknessMeters;
            uint attenuation = PackUnorm8(MathF.Sqrt(depth.X) * 0.25f)
                | (PackUnorm8(MathF.Sqrt(depth.Y) * 0.25f) << 8)
                | (PackUnorm8(MathF.Sqrt(depth.Z) * 0.25f) << 16)
                | (PackUnorm8(p.Transmission) << 24);
            uint coat = PackUnorm8(p.Coat)
                | (PackUnorm8(p.CoatRoughness) << 8)
                | ((uint)(127 + MathF.Round(p.Anisotropy * 127f)) << 16)
                | (PackUnorm8((p.FilmIor - 1f) * 0.5f) << 24);
            uint sheen = (uint)MathF.Round(p.SheenColor.X * 15f)
                | ((uint)MathF.Round(p.SheenColor.Y * 15f) << 4)
                | ((uint)MathF.Round(p.SheenColor.Z * 15f) << 8)
                | ((uint)MathF.Round(p.SheenRoughness * 15f) << 12)
                | ((uint)MathF.Round(p.Sheen * 15f) << 16)
                | ((uint)MathF.Round((p.CoatIor - 1f) * 31.5f) << 20)
                | ((uint)MathF.Round(p.Iridescence * 63f) << 26);
            return new Float4(BitConverter.UInt32BitsToSingle(header), BitConverter.UInt32BitsToSingle(attenuation),
                BitConverter.UInt32BitsToSingle(coat), BitConverter.UInt32BitsToSingle(sheen));
        }

        uint scatter = PackUnorm8(desc.SubsurfaceScatterColor.X)
            | (PackUnorm8(desc.SubsurfaceScatterColor.Y) << Channel1Shift)
            | (PackUnorm8(desc.SubsurfaceScatterColor.Z) << Channel2Shift)
            | (PackUnorm8(desc.SubsurfaceStrength / MaxStrengthRange) << Channel3Shift);

        uint lobes = PackUnorm8(desc.SecondaryLobeWeight)
            | (PackUnorm8(desc.TransmissionStrength / MaxStrengthRange) << Channel1Shift)
            | (PackUnorm8(desc.SelfShadowStrength) << Channel2Shift)
            | (PackUnorm8(desc.LimbusDarkening) << Channel3Shift);

        uint extra = desc.Kind switch
        {
            CharacterSurfaceKind.Anisotropic => BitConverter.SingleToUInt32Bits(desc.PhysicalProfile.Rotation),
            CharacterSurfaceKind.Iridescence => BitConverter.SingleToUInt32Bits(desc.FilmNm),
            CharacterSurfaceKind.ThinTransmission => BitConverter.SingleToUInt32Bits(desc.ThicknessMeters),
            CharacterSurfaceKind.Skin => PackUnorm8(desc.SubsurfaceRadiusMillimeters.X / MaxSkinRadiusMm)
                | (PackUnorm8(desc.SubsurfaceRadiusMillimeters.Y / MaxSkinRadiusMm) << Channel1Shift)
                | (PackUnorm8(desc.SubsurfaceRadiusMillimeters.Z / MaxSkinRadiusMm) << Channel2Shift)
                | (PackUnorm8(desc.ThicknessMeters / MaxSkinThicknessMeters) << Channel3Shift),
            CharacterSurfaceKind.EyeCornea => PackUnorm8(desc.CorneaIor - 1f)
                | (PackUnorm8(desc.IrisDepth) << Channel1Shift),
            CharacterSurfaceKind.HairFiber => PackUnorm8((desc.CuticleShiftRadians + CuticleShiftOffset) / CuticleShiftSpan),
            _ => PackUnorm8(desc.ThicknessMeters / MaxStrengthRange)
        };

        return new Float4(
            BitConverter.UInt32BitsToSingle(header),
            BitConverter.UInt32BitsToSingle(scatter),
            BitConverter.UInt32BitsToSingle(lobes),
            BitConverter.UInt32BitsToSingle(extra));
    }

    private static uint PackUnorm8(float value)
    {
        float clamped = Math.Clamp(float.IsFinite(value) ? value : 0f, 0f, 1f);
        return (uint)MathF.Round(clamped * byte.MaxValue);
    }
}
