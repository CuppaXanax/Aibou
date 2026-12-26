using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>
/// Shared per-triangle geometry and character material packing for GPU Reference (<see cref="GpuPathIntegrator"/>)
/// and dynamic GPU path tracing (<c>DynamicLightingGpuResources</c>).
/// Preserves the 9-<see cref="Vector4"/> triangle stride by storing the compact character BSDF payload in the
/// unused <c>.W</c> channels of slots 3..7.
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

    internal static void PackTriangle(Span<Vector4> data, in RayTriangle triangle, in PathMaterial material)
    {
        Float4 packedCharacter = PackCharacterData(material.CharacterSurface);
        float indirectScale = material.CharacterSurface is { } desc
            ? Math.Clamp(desc.IndirectScale, 0f, 4f)
            : 1f;

        data[0] = new Vector4(triangle.A.Position, triangle.Surface.TwoSided ? 1f : 0f);
        data[1] = new Vector4(triangle.B.Position, material.Metallic);
        data[2] = new Vector4(triangle.C.Position, material.Roughness);
        data[3] = new Vector4(triangle.A.Normal, packedCharacter.x);
        data[4] = new Vector4(triangle.B.Normal, packedCharacter.y);
        data[5] = new Vector4(triangle.C.Normal, packedCharacter.z);
        data[6] = new Vector4(material.BaseColor, packedCharacter.w);
        data[7] = new Vector4(material.Emission, indirectScale);
        data[8] = new Vector4(triangle.A.Color.X, triangle.A.Color.Y, triangle.A.Color.Z, 0f);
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
            // The base roughness already lives in triangle slot 2. Reuse the two header roughness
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
