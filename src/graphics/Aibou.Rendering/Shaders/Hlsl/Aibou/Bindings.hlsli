#pragma once

struct LocalLightData
{
    float4 PositionAndRange;
    float4 ColorAndIntensity;
    float4 DirectionAndType;
    float4 SpotAngles;
};

cbuffer DrawConstants : register(b0, space0)
{
    float4 BaseColor;
    float4 EmissiveCutoff;  // rgb = emissive * strength, a = alphaCutoff
    float4 Surface;         // x = metallic, y = roughness, z = normalScale, w = occlusionStrength
    float4 Npr;             // x = shadeShift, y = toony, z = rimPower, w = outlineWidth
    float4 ShadeColor;      // rgb = shadeColor, a = custom0
    float4 RimColor;        // rgb = rimColor, a = custom1
    uint   BaseTex;
    uint   NormalTex;
    uint   EmissiveTex;
    uint   MetalRoughTex;
    uint   BoneCount;
    float  Morph0;
    uint   DrawFlags;
    uint   Reserved;
};

cbuffer FrameConstants : register(b1, space0)
{
    float4x4 ViewProj;
    float4x4 PrevViewProj;
    float4x4 LightViewProj;
    float4x4 World;
    float4x4 PrevWorld;
    float4 CameraPos;
    float4 LightDir;
    float4 LightColor;       // xyz = color, w = intensity
    float4 LocalLightCounts; // x = count, y = noMotionVectors
    LocalLightData LocalLights[16];
    float4 MaterialCustom[4];
};

cbuffer LightingConstants : register(b2, space0)
{
    float4x4 CascadeViewProj[4];
    float4   CascadeSplits;
    float4   CascadeTexelWorldSize;
    float4   ShadowParams;          // x = atlasSize, y = invAtlasSize, z = depthBias, w = normalOffsetScale
    float4   CameraForward;         // xyz = unit forward, w = cascadeBlendWidth
    float4   SkySh9[9];
    float4   PerezA;
    float4   PerezB;
    float4   PerezC;
    float4   PerezD;
    float4   PerezE;
    float4   ZenithYxy;             // xyz = zenith Yxy, w = radianceScale
    float4   SunToward;             // xyz = unit sun toward, w = cos(sunAngularRadius)
    float4   GroundRadiance;        // xyz = linear ground radiance
    float4   SkyParams;             // x = iblMipCount, y = iblIntensity, z = giIntensity, w = skyIntensity
    float4   GiGridOrigin;          // xyz = min, w = spacing
    float4   GiGridDims;            // xyz = dims, w = invSpacing
    uint4    TexIndices;            // x = shadowMap, y = iblAtlas, z = giProbes, w = featureFlags
    uint4    RsmTexIndices;         // x = rsmAlbedo, y = rsmNormal, z = rsmPosition, w = rsmSize
};

StructuredBuffer<float4x4> CurrBones : register(t0, space0);
StructuredBuffer<float4x4> PrevBones : register(t1, space0);
#ifdef AIBOU_WEBGPU
Texture2D<float4> BaseColorTex : register(t0, space1);
Texture2D<float>  ShadowMapTex : register(t0, space2);
Texture2D<float4> IblAtlasTex  : register(t1, space2);
Texture2D<float4> GiProbesTex  : register(t2, space2);
#else
Texture2D<float4> BindlessTextures[] : register(t0, space1);
#endif
SamplerState LinearWrap  : register(s0, space0);
SamplerState LinearClamp : register(s1, space0);

float4 SampleMaterialTexture(uint texIdx, float2 uv)
{
    if (texIdx == 0xFFFFFFFFu)
    {
        return float4(1.0, 1.0, 1.0, 1.0);
    }
    #ifdef AIBOU_WEBGPU
    return BaseColorTex.Sample(LinearWrap, uv);
    #else
    return BindlessTextures[NonUniformResourceIndex(texIdx)].Sample(LinearWrap, uv);
    #endif
}
