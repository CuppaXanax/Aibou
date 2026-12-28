using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>Analytic rectangle-light integration using a cosine polygon integral and an analytic LTC-style specular warp.</summary>
[ShaderModule("Aibou/Lighting/RectangleLtc")]
internal static partial class RectangleLtcModule
{
    private const float RectanglePi = 3.14159265f;
    private const float VectorEpsilonSquared = 1e-8f;

    /// <summary>
    /// Evaluates the direct radiance from one rectangular subpatch, without a lookup table or point-light falloff.
    /// </summary>
    /// <remarks>
    /// The packed intensity is radiance in nits multiplied by patch area. Divide by that area to recover radiance before
    /// multiplying by the patch's angular extent, which already accounts for area geometrically.
    /// Diffuse irradiance uses the exact spherical cosine-polygon edge integral. Specular uses the same integral after a
    /// view-aligned analytic warp: roughness scales the two tangent coordinates by inverse perceptual-roughness squared.
    /// </remarks>
    internal static Float3 EvaluateRectangleLtc(
        LocalLightData light,
        Float3 worldPos,
        Float3 n,
        Float3 v,
        Float3 baseColor,
        float metallic,
        float roughness)
    {
        float lightType = light.DirectionAndType.w;
        if (lightType != 6.0f && lightType != 7.0f)
        {
            return new Float3(0.0f);
        }

        float width = light.Controls.y;
        float height = light.Controls.z;
        if (width <= 0.0001f || height <= 0.0001f || light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 center = light.PositionAndRange.xyz;
        Float3 centerToReceiver = worldPos - center;
        float centerDistanceSquared = Dot(centerToReceiver, centerToReceiver);
        float range = light.PositionAndRange.w;
        if (range <= 0.0f || centerDistanceSquared >= range * range)
        {
            return new Float3(0.0f);
        }

        Float3 emitterNormal = SafeNormalize(light.DirectionAndType.xyz, new Float3(0.0f, 0.0f, 1.0f));
        float emitterFacing = Dot(emitterNormal, centerToReceiver);
        if (lightType == 6.0f && emitterFacing <= 0.0f)
        {
            return new Float3(0.0f);
        }

        // Two-sided patches reverse their winding on the back face so the direction polygon remains positively oriented.
        Float3 towardReceiverNormal = emitterFacing < 0.0f ? -emitterNormal : emitterNormal;
        Float3 rawTangent = light.SpotAngles.xyz;
        Float3 tangent = rawTangent - emitterNormal * Dot(rawTangent, emitterNormal);
        tangent = SafeNormalize(tangent, SafePerpendicular(emitterNormal));
        Float3 bitangent = SafeNormalize(Cross(tangent, towardReceiverNormal), SafePerpendicular(tangent));

        Float3 halfWidth = tangent * (width * 0.5f);
        Float3 halfHeight = bitangent * (height * 0.5f);
        Float3 p0 = center - halfWidth - halfHeight;
        Float3 p1 = center + halfWidth - halfHeight;
        Float3 p2 = center + halfWidth + halfHeight;
        Float3 p3 = center - halfWidth + halfHeight;

        Float3 d0 = SafeNormalize(p0 - worldPos, new Float3(0.0f, 0.0f, 1.0f));
        Float3 d1 = SafeNormalize(p1 - worldPos, d0);
        Float3 d2 = SafeNormalize(p2 - worldPos, d1);
        Float3 d3 = SafeNormalize(p3 - worldPos, d2);

        Float3 normal = SafeNormalize(n, new Float3(0.0f, 0.0f, 1.0f));
        Float3 view = SafeNormalize(v, normal);
        float cosineIntegral = Max(EvaluateCosinePolygon(d0, d1, d2, d3, normal), 0.0f);
        float nDotV = Saturate(Dot(normal, view));
        float m = Saturate(metallic);
        float r = Clamp(roughness, 0.04f, 1.0f);
        Float3 f0 = Lerp(new Float3(0.04f), baseColor, m);
        Float3 viewFresnel = f0 + (new Float3(1.0f) - f0) * Pow(1.0f - nDotV, 5.0f);
        Float3 diffuse = (new Float3(1.0f) - viewFresnel) * (1.0f - m) * baseColor *
            (cosineIntegral / RectanglePi);

        Float3 reflection = SafeNormalize(normal * (2.0f * Dot(normal, view)) - view, normal);
        Float3 reference = Abs(reflection.z) < 0.999f
            ? new Float3(0.0f, 0.0f, 1.0f)
            : new Float3(0.0f, 1.0f, 0.0f);
        Float3 specTangent = SafeNormalize(Cross(reference, reflection), new Float3(1.0f, 0.0f, 0.0f));
        Float3 specBitangent = Cross(reflection, specTangent);
        float roughnessScale = 1.0f / Max(r * r, 0.04f);
        Float3 s0 = TransformSpecDirection(d0, specTangent, specBitangent, reflection, roughnessScale);
        Float3 s1 = TransformSpecDirection(d1, specTangent, specBitangent, reflection, roughnessScale);
        Float3 s2 = TransformSpecDirection(d2, specTangent, specBitangent, reflection, roughnessScale);
        Float3 s3 = TransformSpecDirection(d3, specTangent, specBitangent, reflection, roughnessScale);
        float specularIntegral = Max(EvaluateCosinePolygon(
            s0, s1, s2, s3, new Float3(0.0f, 0.0f, 1.0f)), 0.0f);
        Float3 specular = viewFresnel * (specularIntegral / RectanglePi);

        float patchArea = width * height;
        Float3 radiance = Max(light.ColorAndIntensity.xyz, new Float3(0.0f)) *
            (light.ColorAndIntensity.w / patchArea);
        return radiance * (diffuse + specular);
    }

    /// <summary>Returns the exact integral of max(dot(normal, direction), 0) over a spherical quadrilateral.</summary>
    internal static float EvaluateCosinePolygon(Float3 a, Float3 b, Float3 c, Float3 d, Float3 normal)
    {
        Float3 n = SafeNormalize(normal, new Float3(0.0f, 0.0f, 1.0f));
        Float3 aN = SafeNormalize(a, new Float3(0.0f, 0.0f, 1.0f));
        Float3 bN = SafeNormalize(b, aN);
        Float3 cN = SafeNormalize(c, bN);
        Float3 dN = SafeNormalize(d, cN);
        float sum = ClippedEdgeIntegral(aN, bN, n) +
            ClippedEdgeIntegral(bN, cN, n) +
            ClippedEdgeIntegral(cN, dN, n) +
            ClippedEdgeIntegral(dN, aN, n);
        float sa = Dot(n, aN);
        float sb = Dot(n, bN);
        float sc = Dot(n, cN);
        float sd = Dot(n, dN);
        if (Max(Max(sa, sb), Max(sc, sd)) <= 0.0f)
        {
            return 0.0f;
        }

        if (Min(Min(sa, sb), Min(sc, sd)) >= 0.0f)
        {
            return sum;
        }

        // The clipped polygon must close on the horizon. Its great-circle arc contributes half its signed angle.
        Float3 exitPoint = HorizonExit(aN, bN, cN, dN, sa, sb, sc, sd);
        Float3 entryPoint = HorizonExit(dN, cN, bN, aN, sd, sc, sb, sa);
        return sum + SphericalEdgeIntegral(exitPoint, entryPoint, n);
    }

    private static Float3 HorizonExit(Float3 a, Float3 b, Float3 c, Float3 d, float sa, float sb, float sc, float sd)
    {
        if (sa >= 0.0f && sb < 0.0f)
        {
            return SafeNormalize(a + (b - a) * (sa / (sa - sb)), a);
        }

        if (sb >= 0.0f && sc < 0.0f)
        {
            return SafeNormalize(b + (c - b) * (sb / (sb - sc)), b);
        }

        if (sc >= 0.0f && sd < 0.0f)
        {
            return SafeNormalize(c + (d - c) * (sc / (sc - sd)), c);
        }

        return SafeNormalize(d + (a - d) * (sd / (sd - sa)), d);
    }

    private static float ClippedEdgeIntegral(Float3 a, Float3 b, Float3 normal)
    {
        float aSide = Dot(normal, a);
        float bSide = Dot(normal, b);
        if (aSide >= 0.0f && bSide >= 0.0f)
        {
            return SphericalEdgeIntegral(a, b, normal);
        }

        if (aSide > 0.0f && bSide < 0.0f)
        {
            float t = aSide / (aSide - bSide);
            Float3 intersection = SafeNormalize(a + (b - a) * t, a);
            return SphericalEdgeIntegral(a, intersection, normal);
        }

        if (aSide < 0.0f && bSide > 0.0f)
        {
            float t = aSide / (aSide - bSide);
            Float3 intersection = SafeNormalize(a + (b - a) * t, b);
            return SphericalEdgeIntegral(intersection, b, normal);
        }

        return 0.0f;
    }

    private static float SphericalEdgeIntegral(Float3 a, Float3 b, Float3 normal)
    {
        Float3 edge = Cross(a, b);
        float edgeLength = Length(edge);
        if (edgeLength <= 0.000001f)
        {
            return 0.0f;
        }

        float angle = Atan2(edgeLength, Clamp(Dot(a, b), -1.0f, 1.0f));
        return 0.5f * angle * Dot(normal, edge / edgeLength);
    }

    private static Float3 TransformSpecDirection(
        Float3 direction,
        Float3 tangent,
        Float3 bitangent,
        Float3 reflection,
        float tangentScale)
    {
        return SafeNormalize(new Float3(
            Dot(direction, tangent) * tangentScale,
            Dot(direction, bitangent) * tangentScale,
            Dot(direction, reflection)), new Float3(0.0f, 0.0f, 1.0f));
    }

    private static Float3 SafePerpendicular(Float3 direction)
    {
        Float3 axis = Abs(direction.z) < 0.9f
            ? new Float3(0.0f, 0.0f, 1.0f)
            : new Float3(0.0f, 1.0f, 0.0f);
        return SafeNormalize(Cross(direction, axis), new Float3(1.0f, 0.0f, 0.0f));
    }

    private static Float3 SafeNormalize(Float3 value, Float3 fallback)
    {
        float lengthSquared = Dot(value, value);
        return lengthSquared > VectorEpsilonSquared ? value * Rsqrt(lengthSquared) : fallback;
    }
}
