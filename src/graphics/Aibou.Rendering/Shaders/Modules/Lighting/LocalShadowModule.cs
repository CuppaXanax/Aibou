using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares local spot-light shadow atlas sampling using linearized depth and a clamped 3x3 texel-fetch PCF filter.
/// </summary>
[ShaderModule("Aibou/Lighting/LocalShadow")]
internal static partial class LocalShadowModule
{
    private static float LinearizeLocalShadowDepth(float ndcZ, float nearZ, float farZ) =>
        (nearZ * farZ) / Max(farZ - ndcZ * (farZ - nearZ), 1e-5f);

    /// <summary>
    /// Evaluates shadowed visibility for a spot light assigned to a slot in the 4x4 local shadow atlas.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded fragment.</param>
    /// <param name="n">The unit world-space surface normal.</param>
    /// <param name="l">The unit vector from the shaded point toward the light.</param>
    /// <param name="shadowSlot">The atlas slot index, or a negative value when unshadowed.</param>
    /// <returns>The light visibility in <c>[0, 1]</c>.</returns>
    internal static float SampleLocalSpotShadow(Float3 worldPos, Float3 n, Float3 l, int shadowSlot)
    {
        if (shadowSlot < 0 ||
            lightingConst.LocalShadowTex.x == InvalidTextureIndex ||
            lightingConst.ClusterBuffers.w == InvalidTextureIndex)
        {
            return 1.0f;
        }

        LocalShadowData sd = localShadowData[(uint)shadowSlot];
        Float4 clip = Mul(new Float4(worldPos, 1.0f), sd.ViewProj);
        if (clip.w <= 1e-6f)
        {
            return 1.0f;
        }

        Float3 ndc = clip.xyz / clip.w;
        Float2 tileUv = new Float2(ndc.x * 0.5f + 0.5f, 0.5f - ndc.y * 0.5f);
        if (tileUv.x <= 0.0f || tileUv.x >= 1.0f || tileUv.y <= 0.0f || tileUv.y >= 1.0f || ndc.z <= 0.0f || ndc.z >= 1.0f)
        {
            return 1.0f;
        }

        float atlasSize = lightingConst.LocalShadowParams.x;
        Float2 tileMinPx = sd.AtlasRect.xy * atlasSize + new Float2(1.0f, 1.0f);
        Float2 tileMaxPx = (sd.AtlasRect.xy + sd.AtlasRect.zw) * atlasSize - new Float2(2.0f, 2.0f);
        Float2 atlasUv = sd.AtlasRect.xy + tileUv * sd.AtlasRect.zw;
        Float2 centerPx = atlasUv * atlasSize;

        float nearZ = sd.DepthParams.x;
        float farZ = sd.DepthParams.y;
        float linearRef = LinearizeLocalShadowDepth(ndc.z, nearZ, farZ);
        float texelWorld = linearRef * sd.DepthParams.z;
        float nDotL = Saturate(Dot(n, l));
        float worldBias = sd.DepthParams.w + texelWorld * (0.75f + 1.5f * (1.0f - nDotL));

        float vis = 0.0f;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                Float2 samplePx = Clamp(centerPx + new Float2((float)dx, (float)dy), tileMinPx, tileMaxPx);
                float depth = localShadowAtlas.Load(new Int3((int)samplePx.x, (int)samplePx.y, 0));
                float linearSample = LinearizeLocalShadowDepth(depth, nearZ, farZ);
                vis += linearSample + worldBias >= linearRef ? 1.0f : 0.0f;
            }
        }

        return vis * (1.0f / 9.0f);
    }
}
