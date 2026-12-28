using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathRandom;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>
/// CPU-callable surface rules shared by path transport, matching the stock raster surface functions.
/// </summary>
[ShaderModule("Aibou/PathSurface")]
internal static partial class PathSurfaceModule
{
    internal const uint TriangleStride = 9u;
    internal const uint MaterialStride = 8u;
    internal const uint TwoSidedFlag = 1u;
    internal const uint CoverageFlag = 2u;
    internal const uint BlendFlag = 4u;
    internal const uint FlagMask = 7u;
    internal const int MaterialIndexShift = 3;
    internal const uint ModelMask = 3u;
    internal const uint ToonModel = 1u;
    internal const uint UnlitModel = 2u;
    internal const uint ApproximateFlag = 8u;
    internal const float NoTangent = -100.0f;
    internal const float NegativeTangentOffset = 16.0f;
    private const float InvPi = 0.318309886f;

    // Compare the same barycentric point in both poses, not camera motion or projection jitter.
    internal static float HistoryLimit(Float3 position, Float3 prior, float depth, float roughness, bool alternate)
    {
        float limit = alternate ? 32.0f : Lerp(8.0f, 32.0f, Saturate(roughness * 2.0f));
        float motion = Length(position - prior) / Max(depth, 0.1f);
        return Lerp(limit, 4.0f, Saturate(motion * 512.0f));
    }

    /// <summary>Converts a filtered color sample to the linear values the raster surfaces shade.</summary>
    internal static Float3 DecodeAuthoredColor(Float3 color) => Pow(Max(color, new Float3(0.0f)), new Float3(2.2f));

    /// <summary>Returns the first tangent-plane axis that packed tangent angles are measured from.</summary>
    internal static Float3 TangentAxis(Float3 normal)
    {
        Float3 up = Abs(normal.y) < 0.99f ? new Float3(0.0f, 1.0f, 0.0f) : new Float3(1.0f, 0.0f, 0.0f);
        return Normalize(Cross(up, normal));
    }

    /// <summary>Applies a tangent-space normal sample using the packed per-triangle tangent.</summary>
    /// <param name="normal">The unit shading normal, already oriented toward the viewer.</param>
    /// <param name="summedNormal">The sum of the three vertex normals.</param>
    /// <param name="packedTangent">The packed tangent angle and handedness.</param>
    /// <param name="sampled">The normal texture sample in [0, 1].</param>
    /// <param name="scale">The authored normal scale.</param>
    internal static Float3 ApplyNormalMap(Float3 normal, Float3 summedNormal, float packedTangent, Float3 sampled, float scale)
    {
        if (packedTangent < -50.0f || Dot(summedNormal, summedNormal) < 1e-8f)
        {
            return normal;
        }

        bool negative = packedTangent > 8.0f;
        float angle = negative ? packedTangent - NegativeTangentOffset : packedTangent;
        Float3 mean = Normalize(summedNormal);
        Float3 axis = TangentAxis(mean);
        Float3 tangent = axis * Cos(angle) + Cross(mean, axis) * Sin(angle);
        Float3 projected = tangent - normal * Dot(normal, tangent);
        if (Dot(projected, projected) <= 1e-8f)
        {
            return normal;
        }

        Float3 t = Normalize(projected);
        Float3 bitangent = Cross(normal, t) * (negative ? -1.0f : 1.0f);
        Float3 decoded = sampled * 2.0f - new Float3(1.0f);
        Float3 mapped = t * (decoded.x * scale) + bitangent * (decoded.y * scale) + normal * decoded.z;
        float lengthSquared = Dot(mapped, mapped);
        return lengthSquared > 1e-8f ? mapped / Sqrt(lengthSquared) : normal;
    }

    /// <summary>Bends a mapped normal the least amount that keeps the viewer above the shading horizon.</summary>
    internal static Float3 FaceViewer(Float3 normal, Float3 view)
    {
        float cosine = Dot(normal, view);
        return cosine < 0.01f ? Normalize(normal + view * (0.01f - cosine)) : normal;
    }

    /// <summary>Evaluates the toon sun response, including its normalization by pi.</summary>
    internal static Float3 EvaluateToonSun(
        Float3 baseColor,
        Float3 shadeColor,
        Float3 rimColor,
        float shadeShift,
        float toony,
        float rimPower,
        float nDotL,
        float nDotV,
        float shadow)
    {
        float width = 1.0f - Clamp(toony, 0.01f, 0.99f);
        float lit = Smoothstep(shadeShift - width, shadeShift + width, nDotL) * shadow;
        float rim = Pow(Saturate(1.0f - nDotV), Max(rimPower, 1.0f));
        return (Lerp(shadeColor, baseColor, lit) + rimColor * (rim * lit)) * InvPi;
    }

    /// <summary>Returns the random value compared with alpha when a ray meets a blended surface.</summary>
    internal static float CoverageRandom(uint seed, uint primitive) =>
        Value(Mix(seed ^ Mix(primitive * 0x9e3779b9u)), 11u);
}