#pragma once
#include "Bindings.hlsli"

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float2 TexCoord : TEXCOORD0;
    float4 Tangent  : TANGENT;
    uint4  Bones    : BLENDINDICES0;
    float4 Weights  : BLENDWEIGHT0;
};

struct VSOutput
{
    float4 Position     : SV_POSITION;
    float3 WorldPos     : POSITION0;
    float3 WorldNormal  : NORMAL0;
    float4 WorldTangent : TANGENT0;
    float2 TexCoord     : TEXCOORD0;
    float4 CurrClip     : TEXCOORD1;
    float4 PrevClip     : TEXCOORD2;
};

struct RsmVSOutput
{
    float4 Position    : SV_POSITION;
    float3 WorldPos    : POSITION0;
    float3 WorldNormal : NORMAL0;
    float2 TexCoord    : TEXCOORD0;
};

float4x4 ComputeSkinMatrix(StructuredBuffer<float4x4> palette, uint4 b, float4 w, uint boneCount)
{
    if (boneCount == 0u)
    {
        return float4x4(
            1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1);
    }

    uint last = boneCount - 1u;
    return palette[min(b.x, last)] * w.x
         + palette[min(b.y, last)] * w.y
         + palette[min(b.z, last)] * w.z
         + palette[min(b.w, last)] * w.w;
}

VSOutput EvaluateVertexFactory(VSInput input)
{
    VSOutput o;
    float3 localPos = input.Position;
    #ifdef AIBOU_MORPH
    localPos += input.Normal * (Morph0 * 0.03);
    #else
    localPos += input.Normal * (Morph0 * 0.03);
    #endif

    float4 worldPos;
    float4 prevWorldPos;
    float3 worldNormal;
    float3 worldTangent;

    #ifdef AIBOU_SKINNED
    float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, BoneCount);
    float4x4 skinPrev = ComputeSkinMatrix(PrevBones, input.Bones, input.Weights, BoneCount);
    worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
    prevWorldPos = mul(mul(skinPrev, float4(localPos, 1.0)), PrevWorld);
    worldNormal = normalize(mul(mul((float3x3)skinCurr, input.Normal), (float3x3)World));
    worldTangent = normalize(mul(mul((float3x3)skinCurr, input.Tangent.xyz), (float3x3)World));
    #else
    if (BoneCount > 0u)
    {
        float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, BoneCount);
        float4x4 skinPrev = ComputeSkinMatrix(PrevBones, input.Bones, input.Weights, BoneCount);
        worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
        prevWorldPos = mul(mul(skinPrev, float4(localPos, 1.0)), PrevWorld);
        worldNormal = normalize(mul(mul((float3x3)skinCurr, input.Normal), (float3x3)World));
        worldTangent = normalize(mul(mul((float3x3)skinCurr, input.Tangent.xyz), (float3x3)World));
    }
    else
    {
        worldPos = mul(float4(localPos, 1.0), World);
        prevWorldPos = mul(float4(localPos, 1.0), PrevWorld);
        worldNormal = normalize(mul(input.Normal, (float3x3)World));
        worldTangent = normalize(mul(input.Tangent.xyz, (float3x3)World));
    }
    #endif

    o.Position = mul(worldPos, ViewProj);
    o.WorldPos = worldPos.xyz;
    o.WorldNormal = worldNormal;
    o.WorldTangent = float4(worldTangent, input.Tangent.w);
    o.TexCoord = input.TexCoord;
    o.CurrClip = o.Position;
    o.PrevClip = mul(prevWorldPos, PrevViewProj);
    return o;
}
