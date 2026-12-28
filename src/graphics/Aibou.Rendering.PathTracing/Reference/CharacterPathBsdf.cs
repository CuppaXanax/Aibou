using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>
/// Evaluates and samples character/principled surface responses in the CPU Reference path tracer using the exact
/// same <see cref="CharacterLobes"/> shader functions as the real-time raster pipeline.
/// </summary>
internal static class CharacterPathBsdf
{
    internal static Float4 Evaluate(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 color,
        in PathMaterial material)
    {
        if (material.CharacterSurface is not CharacterSurfaceTransportDescriptor desc ||
            desc.Kind == CharacterSurfaceKind.Standard ||
            desc.BlendWeight <= 0f)
        {
            return PathBsdf.Evaluate(n, v, l, color, material.Metallic, material.Roughness);
        }

        if (UsesPackedPhysicalResponse(desc.Kind))
        {
            return PathBsdf.EvaluateCharacter(n, v, l, color, material.Metallic, material.Roughness,
                PathTrianglePacking.PackCharacterData(desc));
        }

        float samplingRoughness = Math.Clamp(desc.PrimaryRoughness, 0.1f, 1f);
        Float4 baseEval = PathBsdf.Evaluate(n, v, l, color, material.Metallic, samplingRoughness);
        if (baseEval.w <= 0f)
        {
            return baseEval;
        }

        float nDotL = MathF.Max(ShaderMath.Dot(n, l), 1e-4f);
        Float3 baseResponse = new Float3(baseEval.x, baseEval.y, baseEval.z) * nDotL;
        Float3 tangent = BuildStableTangent(n);
        Float3 bitangent = ShaderMath.Cross(n, tangent);

        Float3 charResponse = desc.Kind switch
        {
            CharacterSurfaceKind.Skin => CharacterLobes.SkinDiffusionDualLobeResponse(
                n, v, l, color,
                ToFloat3(desc.SubsurfaceScatterColor),
                ToFloat3(desc.SubsurfaceRadiusMillimeters),
                desc.SubsurfaceStrength,
                1.25f,
                desc.PrimaryRoughness,
                desc.SecondaryRoughness,
                desc.SecondaryLobeWeight,
                desc.TransmissionStrength,
                desc.ThicknessMeters,
                0f),
            CharacterSurfaceKind.EyeCornea => CharacterLobes.EyeCorneaResponse(
                n, v, l, color,
                ToFloat3(desc.SubsurfaceScatterColor),
                desc.CorneaIor,
                desc.IrisDepth,
                desc.LimbusDarkening,
                desc.PrimaryRoughness,
                desc.SubsurfaceStrength),
            CharacterSurfaceKind.HairFiber => CharacterLobes.HairFiberResponse(
                n, tangent, v, l, color,
                ToFloat3(desc.SubsurfaceScatterColor),
                desc.CuticleShiftRadians,
                desc.TransmissionStrength,
                desc.SelfShadowStrength,
                desc.PrimaryRoughness,
                desc.SecondaryRoughness,
                0f),
            CharacterSurfaceKind.Fabric => CharacterLobes.FabricResponse(
                n, v, l, color,
                ToFloat3(desc.SubsurfaceScatterColor),
                desc.PrimaryRoughness,
                desc.SecondaryRoughness,
                desc.SubsurfaceStrength,
                desc.TransmissionStrength,
                0f),
            _ => CharacterLobes.EvaluateCharacterOrPrincipledResponse(
                n, tangent, bitangent, v, l, color,
                material.Metallic, material.Roughness,
                new Float4(1f, desc.ThicknessMeters, desc.FilmNm, -(float)desc.Kind),
                new Float4(desc.SubsurfaceScatterColor.X, desc.SubsurfaceScatterColor.Y, desc.SubsurfaceScatterColor.Z, desc.SubsurfaceStrength),
                new Float4(desc.SecondaryRoughness, desc.SecondaryLobeWeight, desc.TransmissionStrength, 1.25f),
                new Float4(desc.SubsurfaceRadiusMillimeters.X, desc.SubsurfaceRadiusMillimeters.Y, desc.SubsurfaceRadiusMillimeters.Z, 0f),
                0f,
                baseResponse)
        };

        Float3 blendedResponse = ShaderMath.Lerp(baseResponse, charResponse, Math.Clamp(desc.BlendWeight, 0f, 1f));
        Float3 brdf = blendedResponse / nDotL;
        return new Float4(brdf.x, brdf.y, brdf.z, baseEval.w);
    }

    internal static Float3 Sample(
        Float3 n,
        Float3 v,
        Float3 color,
        in PathMaterial material,
        float select,
        float u,
        float w)
    {
        if (material.CharacterSurface is { } surface && UsesPackedPhysicalResponse(surface.Kind))
        {
            return PathBsdf.SampleCharacter(n, v, color, material.Metallic, material.Roughness,
                PathTrianglePacking.PackCharacterData(surface), select, u, w);
        }
        float roughness = material.CharacterSurface is CharacterSurfaceTransportDescriptor desc &&
                          desc.Kind != CharacterSurfaceKind.Standard &&
                          desc.BlendWeight > 0f
            ? Math.Clamp(desc.PrimaryRoughness, 0.1f, 1f)
            : material.Roughness;
        return PathBsdf.Sample(n, v, color, material.Metallic, roughness, select, u, w);
    }

    private static bool UsesPackedPhysicalResponse(CharacterSurfaceKind kind) =>
        kind is CharacterSurfaceKind.Layered or CharacterSurfaceKind.Clearcoat or CharacterSurfaceKind.Anisotropic
            or CharacterSurfaceKind.Iridescence or CharacterSurfaceKind.ThinTransmission;

    private static Float3 BuildStableTangent(Float3 n)
    {
        Float3 axis = MathF.Abs(n.y) < 0.99f ? new Float3(0f, 1f, 0f) : new Float3(1f, 0f, 0f);
        Float3 t = ShaderMath.Cross(axis, n);
        return ShaderMath.Dot(t, t) > 1e-8f ? ShaderMath.Normalize(t) : new Float3(1f, 0f, 0f);
    }

    private static Float3 ToFloat3(Vector3 v) => new(v.X, v.Y, v.Z);
}
