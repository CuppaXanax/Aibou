#if REPLAY_SURFACE
using Aibou.Shaders;

namespace PackagedSdkReplay.Library;

[AibouShader("SurfaceHooks")]
[ShaderAssetId("6a1bde75-32ab-4d76-a81a-f330ac3ed9f9")]
[ShaderSurface("Hooks", ShaderSurfaceFamily.Standard, AssetId = "8d197e87-f328-4c0d-83bd-e8ec4a75be0b")]
public static partial class SurfaceHooksShader
{
    [SurfaceEvaluator]
    public static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues result = input;
        result.BaseColor = new Float3(1f, 0.02f, 0.01f);
        result.Roughness = 0.8f;
        return result;
    }

    [VertexModifier(0.35f)]
    public static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time) => new Float3(0.35f, 0f, 0f);

    [CoverageEvaluator]
    public static float Coverage(Float2 texCoord, float alpha) =>
        texCoord.x >= 0.45f && texCoord.x <= 0.55f ? 0f : alpha;
}
#endif
