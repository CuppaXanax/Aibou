#pragma once
#include "../Bindings.hlsli"

float3 SampleProbeGi(float3 worldPos, float3 N)
{
    if ((TexIndices.w & 4u) == 0u || TexIndices.z == 0xFFFFFFFFu) return float3(0.0, 0.0, 0.0);
    int dimX = (int)GiGridDims.x;
    int dimY = (int)GiGridDims.y;
    int dimZ = (int)GiGridDims.z;
    if (dimX < 2 || dimY < 2 || dimZ < 2) return float3(0.0, 0.0, 0.0);

    float3 biased = worldPos + N * (GiGridOrigin.w * 0.25);
    float3 g = (biased - GiGridOrigin.xyz) * GiGridDims.w;
    float3 clamped = clamp(g, float3(0.0, 0.0, 0.0), float3(dimX - 1.0001, dimY - 1.0001, dimZ - 1.0001));
    int3 baseIdx = (int3)floor(clamped);
    float3 f = clamped - float3(baseIdx);

    float3 totalIrr = float3(0.0, 0.0, 0.0);
    #ifndef AIBOU_WEBGPU
    Texture2D<float4> probes = BindlessTextures[NonUniformResourceIndex(TexIndices.z)];
    #endif

    [unroll]
    for (int dz = 0; dz < 2; dz++)
    {
        float wz = (dz == 0) ? (1.0 - f.z) : f.z;
        int pk = min(baseIdx.z + dz, dimZ - 1);
        [unroll]
        for (int dy = 0; dy < 2; dy++)
        {
            float wy = (dy == 0) ? (1.0 - f.y) : f.y;
            int pj = min(baseIdx.y + dy, dimY - 1);
            int ty = pk * dimY + pj;
            [unroll]
            for (int dx = 0; dx < 2; dx++)
            {
                float wx = (dx == 0) ? (1.0 - f.x) : f.x;
                float w = wx * wy * wz;
                int pi = min(baseIdx.x + dx, dimX - 1);
                int txBase = pi * 3;
                #ifdef AIBOU_WEBGPU
                float4 shR = GiProbesTex.Load(int3(txBase + 0, ty, 0));
                float4 shG = GiProbesTex.Load(int3(txBase + 1, ty, 0));
                float4 shB = GiProbesTex.Load(int3(txBase + 2, ty, 0));
                #else
                float4 shR = probes.Load(int3(txBase + 0, ty, 0));
                float4 shG = probes.Load(int3(txBase + 1, ty, 0));
                float4 shB = probes.Load(int3(txBase + 2, ty, 0));
                #endif
                float3 irr;
                irr.r = max(0.0, shR.x * 0.28209479 + (shR.y * N.y + shR.z * N.z + shR.w * N.x) * 0.48860251);
                irr.g = max(0.0, shG.x * 0.28209479 + (shG.y * N.y + shG.z * N.z + shG.w * N.x) * 0.48860251);
                irr.b = max(0.0, shB.x * 0.28209479 + (shB.y * N.y + shB.z * N.z + shB.w * N.x) * 0.48860251);
                totalIrr += irr * w;
            }
        }
    }
    return totalIrr;
}
