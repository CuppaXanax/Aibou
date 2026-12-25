using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Samples.Materials;

[AibouShader("Samples/Enamel")]
[ShaderAssetId("bc36f07a-9751-4b44-8f04-6a8469b9b901")]
[ShaderSurface("CelEnamel", ShaderSurfaceFamily.Standard, AssetId = "bc36f07a-9751-4b44-8f04-6a8469b9b902")]
public static partial class EnamelMaterialShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        float tintWeight = Saturate(input.Custom0.w);
        SurfaceValues output = input;
        output.BaseColor = Lerp(input.BaseColor, input.Custom0.xyz, tintWeight);
        output.Roughness = Clamp(input.Roughness * 0.72f, 0.08f, 0.92f);
        return output;
    }

    [LightEvaluator]
    public static Float3 EvaluateLight(
        Float3 baseColor,
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        float roughness)
    {
        float cosine = Max(Dot(normal, lightDir), 0f);
        float band = Smoothstep(0.34f, 0.42f, cosine);
        Float3 diffuse = baseColor * (cosine * (0.16f + 0.84f * band));

        Float3 halfVector = viewDir + lightDir;
        halfVector /= Max(Length(halfVector), 0.0001f);
        float glossPower = 4f + 60f * (1f - roughness) * (1f - roughness);
        float gloss = Pow(Saturate(Dot(normal, halfVector)), glossPower) * cosine;
        return diffuse + new Float3(1f, 0.91f, 0.72f) * (gloss * (1f - roughness) * 0.2f);
    }
}
