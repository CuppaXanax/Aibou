using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("WaveCutout")]
[ShaderSurface("Wave", ShaderSurfaceFamily.Standard)]
internal static partial class WaveCutoutShader
{
    [VertexModifier(0.35f)]
    internal static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time)
    {
        float spatialPhase = restPosition.y * 2f + texCoord.x;
        float spatialWave = 0.12f * ShaderMath.Sin(spatialPhase);
        float temporalShift = 0.18f * ShaderMath.Sin(time * 2f);
        return new Float3(spatialWave + temporalShift, 0f, 0f);
    }

    [CoverageEvaluator]
    internal static float Coverage(Float2 texCoord, float alpha)
    {
        return texCoord.x < 0.5f ? 0f : alpha;
    }
}
