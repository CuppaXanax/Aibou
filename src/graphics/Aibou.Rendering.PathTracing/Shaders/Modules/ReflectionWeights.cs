using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule("Aibou/ReflectionWeights")]
internal static partial class ReflectionWeights
{
    public static float DecodeRoughness(Float3 packed)
    {
        float magnitude = Length(packed);
        return Saturate((magnitude - (magnitude > 1.5f ? 2.0f : 1.0f)) * 4.0f);
    }

    public static float ScreenConfidence(Float2 uv, float depthError, float distanceFraction, float roughness)
    {
        Float2 border = Min(uv, new Float2(1.0f) - uv);
        return Saturate(Min(border.x, border.y) * 12.0f) * Saturate(1.0f - depthError) *
            Saturate((1.0f - distanceFraction) * 4.0f) * Saturate((0.55f - roughness) * 4.0f);
    }

    public static float RayConfidence(float roughness) => Saturate((0.75f - roughness) * 4.0f);

    public static float ProbeWeight(Float3 position, Float4 sphere) =>
        Saturate((1.0f - Length(position - sphere.xyz) / sphere.w) * 4.0f);

    public static float SurfaceAgreement(Float4 center, Float4 other)
    {
        if (other.w <= 0.0f || Abs(other.w - center.w) > Max(0.015f, center.w * 0.02f) ||
            Dot(other.xyz, other.xyz) < 0.1f)
        {
            return 0.0f;
        }
        float alignment = Dot(Normalize(center.xyz), Normalize(other.xyz));
        return Saturate((alignment - 0.9f) * 10.0f) *
            Saturate(1.0f - Abs(DecodeRoughness(center.xyz) - DecodeRoughness(other.xyz)) * 6.0f);
    }
}
