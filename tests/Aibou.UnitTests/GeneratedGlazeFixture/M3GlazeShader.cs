using Aibou.Shaders;

namespace PackagedSdkReplay.Library;

[AibouShader("M3Glaze")]
[ShaderAssetId("6a02bd52-9cc8-47c0-a780-198ae18b07b8")]
[ShaderSurface("M3Glaze", ShaderSurfaceFamily.Standard, AssetId = "3f1b76b3-9449-42c6-92e4-61c35db17edb")]
public static partial class M3GlazeShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        Float4 custom0 = result.Custom0;
        Float4 custom1 = result.Custom1;
        Float4 custom2 = result.Custom2;
        Float4 custom3 = result.Custom3;
        Float4 sampled = SurfaceResources.SampleCustom0(result.TexCoord);
        float custom = custom0.x + custom1.y + custom2.z + custom3.w + sampled.x;
        float geometry = result.RestPosition.x + result.ObjectPosition.y + result.RestNormal.z;
        result.BaseColor = result.BaseColor + new Float3(custom + geometry, custom1.x + custom2.y, custom3.z + sampled.y);
        result.Roughness = result.Roughness + custom0.w + sampled.w;
        return result;
    }

    [LightEvaluator]
    public static Float3 EvaluateLight(
        Float3 baseColor,
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        float roughness) =>
        baseColor * (0.5f + roughness * 0.1f) + normal * viewDir.x + lightDir * 0.01f;
}
