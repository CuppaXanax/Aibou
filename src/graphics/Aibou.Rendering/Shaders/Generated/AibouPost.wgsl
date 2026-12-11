// Precompiled WGSL twin for BuiltInShaders.PostProcessHlsl (WebGPU binding model)

struct PostConstants {
    HdrTextureIndex : u32,
    Exposure : f32,
    VignetteStrength : f32,
    TimeSeconds : f32,
    Flags : u32,
    Pad0 : u32,
    Pad1 : u32,
    Pad2 : u32,
};

@group(0) @binding(0) var<uniform> postConst : PostConstants;
@group(1) @binding(0) var hdrTexture : texture_2d<f32>;
@group(1) @binding(1) var linearClamp : sampler;

struct VSOut {
    @builtin(position) Position : vec4<f32>,
    @location(0) UV : vec2<f32>,
};

@vertex
fn PostVS(@builtin(vertex_index) vertexId : u32) -> VSOut {
    var o : VSOut;
    let uv = vec2<f32>(f32((vertexId << 1u) & 2u), f32(vertexId & 2u));
    o.Position = vec4<f32>(uv * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
    o.UV = uv;
    return o;
}

fn acesFilm(x : vec3<f32>) -> vec3<f32> {
    let a = 2.51;
    let b = 0.03;
    let c = 2.43;
    let d = 0.59;
    let e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), vec3<f32>(0.0), vec3<f32>(1.0));
}

@fragment
fn PostPS(input : VSOut) -> @location(0) vec4<f32> {
    let hdr = textureSample(hdrTexture, linearClamp, input.UV).rgb;
    var mapped : vec3<f32>;
    if ((postConst.Flags & 1u) != 0u) {
        mapped = clamp(hdr, vec3<f32>(0.0), vec3<f32>(1.0));
    } else {
        mapped = acesFilm(hdr * postConst.Exposure);
        let centered = input.UV - vec2<f32>(0.5, 0.5);
        let vig = 1.0 - dot(centered, centered) * postConst.VignetteStrength;
        mapped = mapped * clamp(vig, 0.0, 1.0);
    }

    let srgb = pow(max(mapped, vec3<f32>(0.0)), vec3<f32>(1.0 / 2.2));
    return vec4<f32>(srgb, 1.0);
}
