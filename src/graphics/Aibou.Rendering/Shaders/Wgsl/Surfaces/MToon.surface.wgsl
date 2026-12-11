#pragma once
#include "../Aibou/Surface.wgsli"

fn evaluateSurface(i : SurfaceInput) -> SurfaceOutput {
    var s = defaultSurfaceOutput(i);
    if (i.Material.BaseTex != 0xFFFFFFFFu) {
        let texSample = sampleMaterialTexture(i.Material.BaseTex, i.TexCoord);
        s.BaseColor = s.BaseColor * pow(max(texSample.rgb, vec3<f32>(0.0)), vec3<f32>(2.2));
        s.Alpha = s.Alpha * texSample.a;
    }

    #ifdef AIBOU_EMISSIVE
    s.Emissive = i.Material.EmissiveCutoff.rgb;
    #endif

    return s;
}
