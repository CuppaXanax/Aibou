// Precompiled WGSL twin for BuiltInShaders.SpriteBatchHlsl (WebGPU binding model)

struct SpriteConstants {
    TextureIndex : u32,
    InvWidth : f32,
    InvHeight : f32,
    SamplerMode : u32,
};

@group(0) @binding(0) var<uniform> spriteConst : SpriteConstants;
@group(1) @binding(0) var spriteTexture : texture_2d<f32>;
@group(1) @binding(1) var linearClamp : sampler;
@group(1) @binding(2) var pointClamp : sampler;
@group(1) @binding(3) var linearWrap : sampler;
@group(1) @binding(4) var pointWrap : sampler;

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
fn SpriteVS(input : VSIn) -> VSOut {
    var o : VSOut;
    let ndcX = input.Position.x * spriteConst.InvWidth * 2.0 - 1.0;
    let ndcY = 1.0 - input.Position.y * spriteConst.InvHeight * 2.0;
    o.Position = vec4<f32>(ndcX, ndcY, 0.0, 1.0);
    o.TexCoord = input.TexCoord;
    o.Color = input.Color;
    return o;
}

@fragment
fn SpritePS(input : VSOut) -> @location(0) vec4<f32> {
    var texel : vec4<f32>;
    if (spriteConst.SamplerMode == 1u) {
        texel = textureSample(spriteTexture, pointClamp, input.TexCoord);
    } else if (spriteConst.SamplerMode == 2u) {
        texel = textureSample(spriteTexture, linearWrap, input.TexCoord);
    } else if (spriteConst.SamplerMode == 3u) {
        texel = textureSample(spriteTexture, pointWrap, input.TexCoord);
    } else {
        texel = textureSample(spriteTexture, linearClamp, input.TexCoord);
    }
    return texel * input.Color;
}
