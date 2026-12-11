#include "../Aibou/Bindings.hlsli"
#include "../Aibou/VertexFactory.hlsli"

struct ShadowVSOutput
{
    float4 Position : SV_POSITION;
    float2 TexCoord : TEXCOORD0;
};

ShadowVSOutput ShadowVS(VSInput input)
{
    ShadowVSOutput o;
    float3 localPos = input.Position;
    #ifdef AIBOU_MORPH
    localPos += input.Normal * (Morph0 * 0.03);
    #endif

    #ifdef AIBOU_SKINNED
    float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, BoneCount);
    float4 worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
    #else
    float4 worldPos;
    if (BoneCount > 0u)
    {
        float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, BoneCount);
        worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
    }
    else
    {
        worldPos = mul(float4(localPos, 1.0), World);
    }
    #endif

    o.Position = mul(worldPos, LightViewProj);
    o.TexCoord = input.TexCoord;
    return o;
}

void ShadowAlphaPS(ShadowVSOutput input)
{
    #ifdef AIBOU_ALPHA_TEST
    float alpha = BaseColor.a;
    if (BaseTex != 0xFFFFFFFFu)
    {
        alpha *= SampleMaterialTexture(BaseTex, input.TexCoord).a;
    }
    if (EmissiveCutoff.w > 0.001 && alpha < EmissiveCutoff.w)
    {
        discard;
    }
    #endif
}
