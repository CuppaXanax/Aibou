#pragma once
#include "Bindings.hlsli"

struct MaterialGpuParams
{
    float4 BaseColor;
    float4 EmissiveCutoff;
    float4 Surface;
    float4 Npr;
    float4 ShadeColor;
    float4 RimColor;
    uint   BaseTex;
    uint   NormalTex;
    uint   EmissiveTex;
    uint   MetalRoughTex;
};

struct SurfaceInput
{
    float3 WorldPos;
    float3 WorldNormal;
    float4 WorldTangent;
    float2 TexCoord;
    float4 VertexColor;
    float3 ViewDir;
    float4 ScreenPos;
    MaterialGpuParams Material;
};

struct SurfaceOutput
{
    float3 BaseColor;
    float  Alpha;
    float3 Normal;
    float  Metallic;
    float  Roughness;
    float  Occlusion;
    float3 Emissive;
    float3 ShadeColor;
    float3 RimColor;
};

MaterialGpuParams LoadMaterialGpuParams()
{
    MaterialGpuParams m;
    m.BaseColor = BaseColor;
    m.EmissiveCutoff = EmissiveCutoff;
    m.Surface = Surface;
    m.Npr = Npr;
    m.ShadeColor = ShadeColor;
    m.RimColor = RimColor;
    m.BaseTex = BaseTex;
    m.NormalTex = NormalTex;
    m.EmissiveTex = EmissiveTex;
    m.MetalRoughTex = MetalRoughTex;
    return m;
}

SurfaceOutput DefaultSurfaceOutput(SurfaceInput i)
{
    SurfaceOutput s;
    s.BaseColor = i.Material.BaseColor.rgb;
    s.Alpha = i.Material.BaseColor.a;
    s.Normal = normalize(i.WorldNormal);
    s.Metallic = saturate(i.Material.Surface.x);
    s.Roughness = clamp(i.Material.Surface.y, 0.04, 1.0);
    s.Occlusion = saturate(i.Material.Surface.w > 0.0 ? i.Material.Surface.w : 1.0);
    s.Emissive = float3(0.0, 0.0, 0.0);
    s.ShadeColor = i.Material.ShadeColor.rgb;
    s.RimColor = i.Material.RimColor.rgb;
    return s;
}

float3 ApplyNormalMap(SurfaceInput i, float3 worldN)
{
    #ifdef AIBOU_NORMAL_MAP
    if (i.Material.NormalTex != 0xFFFFFFFFu)
    {
        float3 nTs = SampleMaterialTexture(i.Material.NormalTex, i.TexCoord).xyz * 2.0 - 1.0;
        float scale = i.Material.Surface.z > 0.0 ? i.Material.Surface.z : 1.0;
        nTs.xy *= scale;
        float3 N = normalize(worldN);
        float3 T = normalize(i.WorldTangent.xyz - N * dot(N, i.WorldTangent.xyz));
        float3 B = cross(N, T) * (i.WorldTangent.w < 0.0 ? -1.0 : 1.0);
        return normalize(T * nTs.x + B * nTs.y + N * nTs.z);
    }
    #endif
    return normalize(worldN);
}
