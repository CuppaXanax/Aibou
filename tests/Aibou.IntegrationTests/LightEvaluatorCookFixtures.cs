using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("SurfaceLightingCook")]
[ShaderSurface("SurfaceLightingCook", ShaderSurfaceFamily.Standard)]
internal static partial class SurfaceLightingCookShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        result.BaseColor = SurfaceResources.SampleCustom0(input.TexCoord).xyz * input.VertexColor.xyz;
        return result;
    }

    [SurfaceLighting]
    internal static Float3 Light(SurfaceValues s, LightValues lights) =>
        s.BaseColor * lights.Shadow + lights.LocalLights;
}

[AibouShader("LightEvaluatorCook")]
[ShaderSurface("LightEvaluator", ShaderSurfaceFamily.Standard)]
internal static partial class LightEvaluatorCookShader
{
    [LightEvaluator]
    internal static Float3 EvaluateLight(Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness)
    {
        float nDotL = ShaderMath.Max(ShaderMath.Dot(normal, lightDir), 0.0f);
        return baseColor * (nDotL / 3.14159265f);
    }
}

[AibouShader("CombinedLightEvaluatorCook")]
[ShaderSurface("CombinedLightEvaluator", ShaderSurfaceFamily.Standard)]
internal static partial class CombinedLightEvaluatorCookShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        Float4 custom = SurfaceResources.SampleCustom0(input.TexCoord);
        result.BaseColor = input.BaseColor * new Float3(custom.x, custom.y, custom.z);
        return result;
    }

    [VertexModifier(0.1f)]
    internal static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time)
    {
        return new Float3(0.0f, 0.01f * ShaderMath.Sin(time + restPosition.y), 0.0f);
    }

    [CoverageEvaluator]
    internal static float Coverage(Float2 texCoord, float alpha)
    {
        return texCoord.x < 0.5f ? alpha : alpha * 0.9f;
    }

    [LightEvaluator]
    internal static Float3 EvaluateLight(Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness)
    {
        float nDotL = ShaderMath.Max(ShaderMath.Dot(normal, lightDir), 0.0f);
        return baseColor * (nDotL / 3.14159265f);
    }
}

[AibouShader("SurfaceHooksCook")]
[ShaderSurface("SurfaceHooks", ShaderSurfaceFamily.Standard)]
internal static partial class SurfaceHooksCookShader
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        Float4 custom = SurfaceResources.SampleCustom0(input.TexCoord);
        result.BaseColor = input.BaseColor * new Float3(custom.x, custom.y, custom.z);
        return result;
    }

    [VertexModifier(0.1f)]
    internal static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time) =>
        new(0.01f * ShaderMath.Sin(time + restPosition.y), 0.0f, 0.0f);

    [CoverageEvaluator]
    internal static float Coverage(Float2 texCoord, float alpha) =>
        texCoord.x < 0.5f ? alpha : alpha * 0.9f;
}
