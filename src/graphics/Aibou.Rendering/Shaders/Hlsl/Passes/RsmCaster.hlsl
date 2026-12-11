#include "../Aibou/Bindings.hlsli"
#include "../Aibou/VertexFactory.hlsli"

struct RsmPSOutput
{
    float4 Albedo   : SV_TARGET0;
    float4 Normal   : SV_TARGET1;
    float4 Position : SV_TARGET2;
};

RsmVSOutput RsmVS(VSInput input)
{
    RsmVSOutput o;
    float3 localPos = input.Position;
    #ifdef AIBOU_MORPH
    localPos += input.Normal * (Morph0 * 0.03);
    #endif

    float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, BoneCount);
    float4 worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
    float3 worldNormal = normalize(mul(mul((float3x3)skinCurr, input.Normal), (float3x3)World));

    o.Position = mul(worldPos, LightViewProj);
    o.WorldPos = worldPos.xyz;
    o.WorldNormal = worldNormal;
    o.TexCoord = input.TexCoord;
    return o;
}

RsmPSOutput RsmPS(RsmVSOutput input)
{
    RsmPSOutput o;
    float4 albedo = BaseColor;
    if (BaseTex != 0xFFFFFFFFu)
    {
        float4 texSample = SampleMaterialTexture(BaseTex, input.TexCoord);
        albedo.rgb *= pow(max(texSample.rgb, 0.0), 2.2);
        albedo.a *= texSample.a;
    }
    #ifdef AIBOU_ALPHA_TEST
    if (EmissiveCutoff.w > 0.001 && albedo.a < EmissiveCutoff.w)
    {
        discard;
    }
    #endif
    o.Albedo = float4(saturate(albedo.rgb), 1.0);
    o.Normal = float4(normalize(input.WorldNormal) * 0.5 + 0.5, 1.0);
    o.Position = float4(input.WorldPos, 1.0);
    return o;
}
