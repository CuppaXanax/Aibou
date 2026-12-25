using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace PackagedSdkReplay.M3Library;

[AibouShader("SurfaceReplayM3")]
[ShaderAssetId("6c3d82f4-2e77-44b3-a986-f18c75cf44a9")]
[ShaderSurface("SurfaceReplayM3", ShaderSurfaceFamily.Standard, AssetId = "60a410dd-00ae-4624-8e2d-bb159f08cedf")]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
[SurfaceParameter("FinishRoughness", 1, 0.45f)]
public static partial class SurfaceReplayM3Shader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        Float4 sampledPigment = SurfaceResources.SampleCustom0(input.TexCoord);
        result.BaseColor = M3PigmentModule.Apply(
            input.BaseColor,
            sampledPigment,
            input.Custom0,
            input.RestPosition,
            input.ObjectPosition,
            input.RestNormal,
            input.Custom1,
            input.Custom2,
            input.Custom3);
        result.Roughness = input.Custom1.x;
        return result;
    }

    [LightEvaluator]
    public static Float3 EvaluateLight(
        Float3 baseColor,
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        float roughness)
    {
        float cosine = Max(Dot(normal, lightDir), 0.0f);
        float response = 1.0f - roughness * roughness * 0.85f;
        return baseColor * (cosine * response);
    }
}
