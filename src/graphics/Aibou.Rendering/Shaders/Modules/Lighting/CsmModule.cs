using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares cascaded shadow map sampling, published as the <c>Hlsl/Aibou/Lighting/Csm.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/Csm.wgsli</c> include files.
/// </summary>
[ShaderModule(HlslPath = "Hlsl/Aibou/Lighting/Csm.hlsli", WgslPath = "Wgsl/Aibou/Lighting/Csm.wgsli")]
internal static partial class CsmModule
{
    /// <summary>
    /// Selects the shadow cascade for a view depth and returns a 4x4 percentage-closer filtered visibility.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal used for the normal offset bias.</param>
    /// <param name="viewDepth">The linear view depth of the shaded point.</param>
    /// <returns>The light visibility in [0, 1].</returns>
    internal static float SampleShadowCascade(Float3 worldPos, Float3 n, float viewDepth)
    {
        if ((lightingConst.TexIndices.w & 1u) == 0u || lightingConst.TexIndices.x == InvalidTextureIndex)
        {
            return 1.0f;
        }

        if (viewDepth >= lightingConst.CascadeSplits.w || viewDepth < 0.0f)
        {
            return 1.0f;
        }

        uint c = 3u;
        float texelSize = lightingConst.CascadeTexelWorldSize.w;
        if (viewDepth < lightingConst.CascadeSplits.x)
        {
            c = 0u;
            texelSize = lightingConst.CascadeTexelWorldSize.x;
        }
        else if (viewDepth < lightingConst.CascadeSplits.y)
        {
            c = 1u;
            texelSize = lightingConst.CascadeTexelWorldSize.y;
        }
        else if (viewDepth < lightingConst.CascadeSplits.z)
        {
            c = 2u;
            texelSize = lightingConst.CascadeTexelWorldSize.z;
        }

        Float3 biasedPos = worldPos + n * (texelSize * lightingConst.ShadowParams.w);
        Float4 clip = Mul(new Float4(biasedPos, 1.0f), lightingConst.CascadeViewProj[c]);
        Float3 ndc = clip.xyz / Max(Abs(clip.w), 1e-6f);
        Float2 tileUv = new Float2(ndc.x * 0.5f + 0.5f, 0.5f - ndc.y * 0.5f);
        if (tileUv.x < 0.002f || tileUv.x > 0.998f || tileUv.y < 0.002f || tileUv.y > 0.998f || ndc.z <= 0.0f || ndc.z >= 1.0f)
        {
            return 1.0f;
        }

        Float2 atlasUv = (tileUv + new Float2((float)(c & 1u), (float)(c >> 1))) * 0.5f;
        float zRef = ndc.z - lightingConst.ShadowParams.z;
        float invAtlas = lightingConst.ShadowParams.y;
        Float4 g0;
        Float4 g1;
        Float4 g2;
        Float4 g3;
        if (ShaderTarget.IsWgsl)
        {
            g0 = shadowMapTex.GatherRed(shadowSampler, atlasUv + new Float2(-0.5f, -0.5f) * invAtlas);
            g1 = shadowMapTex.GatherRed(shadowSampler, atlasUv + new Float2(0.5f, -0.5f) * invAtlas);
            g2 = shadowMapTex.GatherRed(shadowSampler, atlasUv + new Float2(-0.5f, 0.5f) * invAtlas);
            g3 = shadowMapTex.GatherRed(shadowSampler, atlasUv + new Float2(0.5f, 0.5f) * invAtlas);
        }
        else
        {
            GpuTexture2D<Float4> sm = BindlessTextures[NonUniform(lightingConst.TexIndices.x)];
            g0 = sm.GatherRed(linearClamp, atlasUv + new Float2(-0.5f, -0.5f) * invAtlas);
            g1 = sm.GatherRed(linearClamp, atlasUv + new Float2(0.5f, -0.5f) * invAtlas);
            g2 = sm.GatherRed(linearClamp, atlasUv + new Float2(-0.5f, 0.5f) * invAtlas);
            g3 = sm.GatherRed(linearClamp, atlasUv + new Float2(0.5f, 0.5f) * invAtlas);
        }

        Float4 zRef4 = new Float4(zRef);
        Float4 s = Step(zRef4, g0) + Step(zRef4, g1) + Step(zRef4, g2) + Step(zRef4, g3);
        return (s.x + s.y + s.z + s.w) * 0.0625f;
    }
}