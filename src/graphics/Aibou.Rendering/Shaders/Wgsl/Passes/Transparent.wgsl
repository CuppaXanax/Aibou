#include "../Aibou/Bindings.wgsli"
#include "../Aibou/VertexFactory.wgsli"
#include "../Aibou/Surface.wgsli"
#include "../Aibou/Lighting/Csm.wgsli"
#include "../Aibou/Lighting/Pbr.wgsli"
#include "../Aibou/Lighting/MToon.wgsli"
#include <AibouSurface>

fn shadeSurface(
    s : SurfaceOutput,
    worldPos : vec3<f32>,
    V : vec3<f32>,
    L : vec3<f32>,
    shadowFactor : f32) -> ShadeResult {
    #ifdef AIBOU_SHADING_UNLIT
    var res : ShadeResult;
    res.DirectColor = s.BaseColor + s.Emissive;
    res.IndirectColor = vec3<f32>(0.0);
    return res;
    #elif defined(AIBOU_SHADING_MTOON)
    return shadeMToonSurface(s, worldPos, V, L, shadowFactor);
    #else
    return shadePbrSurface(s, worldPos, V, L, shadowFactor);
    #endif
}

@vertex
fn MainVS(input : VSInput) -> VSOutput {
    return evaluateVertexFactory(input);
}

@fragment
fn TransparentPS(input : VSOutput, @builtin(front_facing) isFrontFace : bool) -> @location(0) vec4<f32> {
    var si : SurfaceInput;
    si.WorldPos = input.WorldPos;
    si.WorldNormal = normalize(input.WorldNormal);
    #ifdef AIBOU_DOUBLE_SIDED
    si.WorldNormal = select(-si.WorldNormal, si.WorldNormal, isFrontFace);
    #endif
    si.WorldTangent = input.WorldTangent;
    si.TexCoord = input.TexCoord;
    si.VertexColor = vec4<f32>(1.0, 1.0, 1.0, 1.0);
    si.ViewDir = normalize(frameConst.CameraPos.xyz - input.WorldPos);
    si.ScreenPos = input.Position;
    si.Material = loadMaterialGpuParams();

    let s = evaluateSurface(si);

    #ifdef AIBOU_ALPHA_TEST
    if (drawConst.EmissiveCutoff.w > 0.001 && s.Alpha < drawConst.EmissiveCutoff.w) {
        discard;
    }
    #endif

    let N = normalize(s.Normal);
    let V = si.ViewDir;
    let L = normalize(-frameConst.LightDir.xyz);
    let viewDepth = max(dot(input.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001);
    let shadowFactor = sampleShadowCascade(input.WorldPos, N, viewDepth);

    let shaded = shadeSurface(s, input.WorldPos, V, L, shadowFactor);
    return vec4<f32>(shaded.DirectColor + shaded.IndirectColor, s.Alpha);
}
