#include "../Aibou/Bindings.hlsli"
#include "../Aibou/VertexFactory.hlsli"
#include "../Aibou/Surface.hlsli"
#include "../Aibou/Lighting/Csm.hlsli"
#include "../Aibou/Lighting/Pbr.hlsli"
#include "../Aibou/Lighting/MToon.hlsli"
#include <AibouSurface>

void ShadeSurface(
    SurfaceOutput s,
    float3 worldPos,
    float3 V,
    float3 L,
    float shadowFactor,
    out float3 directColor,
    out float3 indirectColor)
{
    #ifdef AIBOU_SHADING_UNLIT
    directColor = s.BaseColor + s.Emissive;
    indirectColor = float3(0.0, 0.0, 0.0);
    #elif defined(AIBOU_SHADING_MTOON)
    ShadeMToonSurface(s, worldPos, V, L, shadowFactor, directColor, indirectColor);
    #else
    ShadePbrSurface(s, worldPos, V, L, shadowFactor, directColor, indirectColor);
    #endif
}

VSOutput MainVS(VSInput input)
{
    return EvaluateVertexFactory(input);
}

float4 TransparentPS(VSOutput input
#ifdef AIBOU_DOUBLE_SIDED
    , bool isFrontFace : SV_IsFrontFace
#endif
    ) : SV_TARGET0
{
    SurfaceInput si;
    si.WorldPos = input.WorldPos;
    si.WorldNormal = normalize(input.WorldNormal);
    #ifdef AIBOU_DOUBLE_SIDED
    if (!isFrontFace)
    {
        si.WorldNormal = -si.WorldNormal;
    }
    #endif
    si.WorldTangent = input.WorldTangent;
    si.TexCoord = input.TexCoord;
    si.VertexColor = float4(1.0, 1.0, 1.0, 1.0);
    si.ViewDir = normalize(CameraPos.xyz - input.WorldPos);
    si.ScreenPos = input.Position;
    si.Material = LoadMaterialGpuParams();

    SurfaceOutput s = EvaluateSurface(si);

    #ifdef AIBOU_ALPHA_TEST
    if (EmissiveCutoff.w > 0.001 && s.Alpha < EmissiveCutoff.w)
    {
        discard;
    }
    #endif

    float3 N = normalize(s.Normal);
    float3 V = si.ViewDir;
    float3 L = normalize(-LightDir.xyz);
    float viewDepth = max(dot(input.WorldPos - CameraPos.xyz, CameraForward.xyz), 0.001);
    float shadowFactor = SampleShadowCascade(input.WorldPos, N, viewDepth);

    float3 directColor;
    float3 indirectColor;
    ShadeSurface(s, input.WorldPos, V, L, shadowFactor, directColor, indirectColor);

    return float4(directColor + indirectColor, s.Alpha);
}
