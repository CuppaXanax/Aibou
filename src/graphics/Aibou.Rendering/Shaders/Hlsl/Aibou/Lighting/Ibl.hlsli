#pragma once
#include "../Bindings.hlsli"

float2 OctEncode(float3 n)
{
    n /= (abs(n.x) + abs(n.y) + abs(n.z));
    if (n.y < 0.0)
    {
        float2 s = float2(n.x >= 0.0 ? 1.0 : -1.0, n.z >= 0.0 ? 1.0 : -1.0);
        n.xz = (1.0 - abs(n.zx)) * s;
    }
    return n.xz * 0.5 + 0.5;
}

float3 EvalSh9(float3 n)
{
    float3 r =
        SkySh9[0].rgb * 0.28209479 +
        SkySh9[1].rgb * (0.48860251 * n.y) +
        SkySh9[2].rgb * (0.48860251 * n.z) +
        SkySh9[3].rgb * (0.48860251 * n.x) +
        SkySh9[4].rgb * (1.09254843 * n.x * n.y) +
        SkySh9[5].rgb * (1.09254843 * n.y * n.z) +
        SkySh9[6].rgb * (0.31539157 * (3.0 * n.z * n.z - 1.0)) +
        SkySh9[7].rgb * (1.09254843 * n.x * n.z) +
        SkySh9[8].rgb * (0.54627422 * (n.x * n.x - n.y * n.y));
    return max(r, 0.0);
}

float2 EnvBrdfApprox(float roughness, float NdotV)
{
    const float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * NdotV)) * r.x + r.y;
    return float2(-1.04, 1.04) * a004 + r.zw;
}

float3 SampleIblAtlas(float3 reflDir, float roughness)
{
    if (TexIndices.y == 0xFFFFFFFFu) return float3(0.0, 0.0, 0.0);
    float2 octUv = OctEncode(normalize(reflDir));
    float2 inset = octUv * (62.0 / 64.0) + (1.0 / 64.0);
    float maxMip = max(SkyParams.x - 1.0, 1.0);
    float fLevel = clamp(roughness * maxMip, 0.0, maxMip);
    uint l0 = (uint)floor(fLevel);
    uint l1 = min(l0 + 1u, (uint)maxMip);
    float fracL = fLevel - float(l0);

    float2 uv0 = float2((float(l0) + inset.x) * 0.2, inset.y);
    float2 uv1 = float2((float(l1) + inset.x) * 0.2, inset.y);
    #ifdef AIBOU_WEBGPU
    float3 c0 = IblAtlasTex.SampleLevel(LinearClamp, uv0, 0.0).rgb;
    float3 c1 = IblAtlasTex.SampleLevel(LinearClamp, uv1, 0.0).rgb;
    #else
    Texture2D<float4> ibl = BindlessTextures[NonUniformResourceIndex(TexIndices.y)];
    float3 c0 = ibl.SampleLevel(LinearClamp, uv0, 0.0).rgb;
    float3 c1 = ibl.SampleLevel(LinearClamp, uv1, 0.0).rgb;
    #endif
    return lerp(c0, c1, fracL);
}
