using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Samples.Materials;

[AibouShader("Samples/Clay")]
[ShaderAssetId("e5b25ed7-1311-4e50-ae3d-3f45c8b89901")]
[ShaderSurface("Triplanar", ShaderSurfaceFamily.Standard, AssetId = "e5b25ed7-1311-4e50-ae3d-3f45c8b89902")]
public static partial class ClayMaterialShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        Float3 normal = input.RestNormal;
        Float3 weights = normal * normal;
        weights *= weights;
        weights /= Max(weights.x + weights.y + weights.z, 0.0001f);

        Float3 position = input.RestPosition;
        float scale = Max(input.Custom2.x, 0.01f);
        Float2 offset = new Float2(0.5f);
        Float4 xProjection = SurfaceResources.SampleCustom0(new Float2(position.y, position.z) * scale + offset);
        Float4 yProjection = SurfaceResources.SampleCustom0(new Float2(position.z, position.x) * scale + offset);
        Float4 zProjection = SurfaceResources.SampleCustom0(new Float2(position.x, position.y) * scale + offset);
        Float4 detail = xProjection * weights.x + yProjection * weights.y + zProjection * weights.z;

        float tintWeight = Saturate(input.Custom0.w);
        Float3 tint = Lerp(new Float3(1f), input.Custom0.xyz, tintWeight);
        float detailWeight = Saturate(input.Custom1.x);
        Float3 pigment = new Float3(0.65f) + detail.xyz * 0.7f;

        SurfaceValues output = input;
        output.BaseColor = input.BaseColor * tint * Lerp(new Float3(1f), pigment, detailWeight);
        output.Roughness = Clamp(input.Roughness + (detail.y - 0.5f) * (0.28f * detailWeight), 0.18f, 0.96f);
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
        float clayBand = 0.62f + 0.38f * Smoothstep(0.18f, 0.86f, cosine);
        Float3 response = baseColor * (cosine * clayBand);

        Float3 halfVector = viewDir + lightDir;
        halfVector /= Max(Length(halfVector), 0.0001f);
        float highlightPower = 2f + 24f * (1f - roughness) * (1f - roughness);
        float highlight = Pow(Saturate(Dot(normal, halfVector)), highlightPower) * cosine;
        return response + new Float3(1f, 0.82f, 0.61f) * (highlight * (1f - roughness) * 0.12f);
    }
}
