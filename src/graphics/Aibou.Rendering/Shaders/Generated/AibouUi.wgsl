// Precompiled WGSL twin for BuiltInShaders.UiOverlayHlsl (WebGPU binding model)

struct UiConstants {
    TextureIndex : u32,
    InvWidth : f32,
    InvHeight : f32,
    Pad : u32,
};

@group(0) @binding(0) var<uniform> uiConst : UiConstants;
@group(1) @binding(0) var uiTexture : texture_2d<f32>;
@group(1) @binding(1) var linearClamp : sampler;

struct VSIn {
    @location(0) Position : vec2<f32>,
    @location(1) TexCoord : vec2<f32>,
    @location(2) Color : vec4<f32>,
};

struct VSOut {
    @builtin(position) Position : vec4<f32>,
    @location(0) TexCoord : vec2<f32>,
    @location(1) Color : vec4<f32>,
};

@vertex
fn UiVS(input : VSIn) -> VSOut {
    var o : VSOut;
    let ndcX = input.Position.x * uiConst.InvWidth * 2.0 - 1.0;
    let ndcY = 1.0 - input.Position.y * uiConst.InvHeight * 2.0;
    o.Position = vec4<f32>(ndcX, ndcY, 0.0, 1.0);
    o.TexCoord = input.TexCoord;
    o.Color = input.Color;
    return o;
}

@fragment
fn UiPS(input : VSOut) -> @location(0) vec4<f32> {
    let texel = textureSample(uiTexture, linearClamp, input.TexCoord);
    return texel * input.Color;
}
