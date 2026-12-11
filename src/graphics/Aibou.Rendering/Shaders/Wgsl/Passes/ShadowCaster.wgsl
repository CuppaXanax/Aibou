#include "../Aibou/Bindings.wgsli"
#include "../Aibou/VertexFactory.wgsli"

struct ShadowVSOutput {
    @builtin(position) Position : vec4<f32>,
    @location(0) TexCoord : vec2<f32>,
};

@vertex
fn ShadowVS(input : VSInput) -> ShadowVSOutput {
    var o : ShadowVSOutput;
    let localPos = input.Position + input.Normal * (drawConst.Morph0 * 0.03);
    let skinCurr = computeSkinCurr(input.Bones, input.Weights, drawConst.BoneCount);
    let worldPos = (skinCurr * vec4<f32>(localPos, 1.0)) * frameConst.World;
    o.Position = worldPos * frameConst.LightViewProj;
    o.TexCoord = input.TexCoord;
    return o;
}

@fragment
fn ShadowAlphaPS(input : ShadowVSOutput) {
    #ifdef AIBOU_ALPHA_TEST
    var alpha = drawConst.BaseColor.a;
    if (drawConst.BaseTex != 0xFFFFFFFFu) {
        alpha = alpha * sampleMaterialTexture(drawConst.BaseTex, input.TexCoord).a;
    }
    if (drawConst.EmissiveCutoff.w > 0.001 && alpha < drawConst.EmissiveCutoff.w) {
        discard;
    }
    #endif
}
