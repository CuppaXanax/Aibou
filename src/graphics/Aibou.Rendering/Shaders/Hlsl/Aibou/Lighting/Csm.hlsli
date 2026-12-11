#pragma once
#include "../Bindings.hlsli"

float SampleShadowCascade(float3 worldPos, float3 N, float viewDepth)
{
    if ((TexIndices.w & 1u) == 0u || TexIndices.x == 0xFFFFFFFFu) return 1.0;
    if (viewDepth >= CascadeSplits.w || viewDepth < 0.0) return 1.0;

    uint c = 3u;
    if (viewDepth < CascadeSplits.x) c = 0u;
    else if (viewDepth < CascadeSplits.y) c = 1u;
    else if (viewDepth < CascadeSplits.z) c = 2u;

    float texelSize = (c == 0u) ? CascadeTexelWorldSize.x :
                      (c == 1u) ? CascadeTexelWorldSize.y :
                      (c == 2u) ? CascadeTexelWorldSize.z : CascadeTexelWorldSize.w;

    float3 biasedPos = worldPos + N * (texelSize * ShadowParams.w);
    float4 clip = mul(float4(biasedPos, 1.0), CascadeViewProj[c]);
    float3 ndc = clip.xyz / max(abs(clip.w), 1e-6);
    float2 tileUv = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
    if (tileUv.x < 0.002 || tileUv.x > 0.998 || tileUv.y < 0.002 || tileUv.y > 0.998 || ndc.z <= 0.0 || ndc.z >= 1.0)
    {
        return 1.0;
    }

    float2 atlasUv = (tileUv + float2(float(c & 1u), float(c >> 1u))) * 0.5;
    float zRef = ndc.z - ShadowParams.z;
    float invAtlas = ShadowParams.y;

    #ifdef AIBOU_WEBGPU
    float4 g0 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2(-0.5, -0.5) * invAtlas);
    float4 g1 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2( 0.5, -0.5) * invAtlas);
    float4 g2 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2(-0.5,  0.5) * invAtlas);
    float4 g3 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2( 0.5,  0.5) * invAtlas);
    #else
    Texture2D<float4> sm = BindlessTextures[NonUniformResourceIndex(TexIndices.x)];
    float4 g0 = sm.GatherRed(LinearClamp, atlasUv + float2(-0.5, -0.5) * invAtlas);
    float4 g1 = sm.GatherRed(LinearClamp, atlasUv + float2( 0.5, -0.5) * invAtlas);
    float4 g2 = sm.GatherRed(LinearClamp, atlasUv + float2(-0.5,  0.5) * invAtlas);
    float4 g3 = sm.GatherRed(LinearClamp, atlasUv + float2( 0.5,  0.5) * invAtlas);
    #endif

    float4 s = step(zRef, g0) + step(zRef, g1) + step(zRef, g2) + step(zRef, g3);
    return (s.x + s.y + s.z + s.w) * 0.0625;
}
