#include "../Aibou/Bindings.wgsli"
#include "../Aibou/VertexFactory.wgsli"

struct RsmPSOutput {
    @location(0) Albedo : vec4<f32>,
    @location(1) Normal : vec4<f32>,
    @location(2) Position : vec4<f32>,
};

@vertex
fn RsmVS(input : VSInput) -> RsmVSOutput {
    var o : RsmVSOutput;
    let localPos = input.Position + input.Normal * (drawConst.Morph0 * 0.03);
    let skinCurr = computeSkinCurr(input.Bones, input.Weights, drawConst.BoneCount);
    let worldPos = (skinCurr * vec4<f32>(localPos, 1.0)) * frameConst.World;
    let skinNormal = (skinCurr * vec4<f32>(input.Normal, 0.0)).xyz;
    let worldNormal = normalize((vec4<f32>(skinNormal, 0.0) * frameConst.World).xyz);
    o.Position = worldPos * frameConst.LightViewProj;
    o.WorldPos = worldPos.xyz;
    o.WorldNormal = worldNormal;
    o.TexCoord = input.TexCoord;
    return o;
}

@fragment
fn RsmPS(input : RsmVSOutput) -> RsmPSOutput {
    var o : RsmPSOutput;
    var albedo = drawConst.BaseColor;
    if (drawConst.BaseTex != 0xFFFFFFFFu) {
        let texSample = sampleMaterialTexture(drawConst.BaseTex, input.TexCoord);
        albedo = vec4<f32>(albedo.rgb * pow(max(texSample.rgb, vec3<f32>(0.0)), vec3<f32>(2.2)), albedo.a * texSample.a);
    }
    #ifdef AIBOU_ALPHA_TEST
    if (drawConst.EmissiveCutoff.w > 0.001 && albedo.a < drawConst.EmissiveCutoff.w) {
        discard;
    }
    #endif
    o.Albedo = vec4<f32>(clamp(albedo.rgb, vec3<f32>(0.0), vec3<f32>(1.0)), 1.0);
    o.Normal = vec4<f32>(normalize(input.WorldNormal) * 0.5 + vec3<f32>(0.5), 1.0);
    o.Position = vec4<f32>(input.WorldPos, 1.0);
    return o;
}
