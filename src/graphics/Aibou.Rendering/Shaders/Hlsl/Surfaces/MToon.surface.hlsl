#pragma once
#include "../Aibou/Surface.hlsli"

SurfaceOutput EvaluateSurface(SurfaceInput i)
{
    SurfaceOutput s = DefaultSurfaceOutput(i);
    if (i.Material.BaseTex != 0xFFFFFFFFu)
    {
        float4 texSample = SampleMaterialTexture(i.Material.BaseTex, i.TexCoord);
        s.BaseColor *= pow(max(texSample.rgb, 0.0), 2.2);
        s.Alpha *= texSample.a;
    }

    s.Normal = ApplyNormalMap(i, i.WorldNormal);

    #ifdef AIBOU_EMISSIVE
    s.Emissive = i.Material.EmissiveCutoff.rgb;
    if (i.Material.EmissiveTex != 0xFFFFFFFFu)
    {
        float3 emTex = SampleMaterialTexture(i.Material.EmissiveTex, i.TexCoord).rgb;
        s.Emissive *= pow(max(emTex, 0.0), 2.2);
    }
    #endif

    return s;
}
