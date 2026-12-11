// Precompiled WGSL twin for BuiltInShaders.PostProcessHlsl (WebGPU binding model)

struct PostConstants {
    HdrTextureIndex : u32,
    Exposure : f32,
    VignetteStrength : f32,
    TimeSeconds : f32,
    Flags : u32,
    TonemapMode : u32,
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

fn agxContrast(x : vec3<f32>) -> vec3<f32> {
    let x2 = x * x;
    let x4 = x2 * x2;
    return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - vec3<f32>(0.00232);
}

fn agx(color : vec3<f32>) -> vec3<f32> {
    let inset = mat3x3<f32>(
        vec3<f32>(0.842479062253094, 0.0423282422610123, 0.0423756549057051),
        vec3<f32>(0.0784335999999992, 0.878468636469772, 0.0784336),
        vec3<f32>(0.0792237451477643, 0.0791661274605434, 0.879142973793104));
    let outset = mat3x3<f32>(
        vec3<f32>(1.19687900512017, -0.0528968517574562, -0.0529716355144438),
        vec3<f32>(-0.0980208811401368, 1.15190312990417, -0.0980434501171241),
        vec3<f32>(-0.0990297440797205, -0.0989611768448433, 1.15107367264116));
    let minEv = -12.47393;
    let maxEv = 4.026069;

    var c = inset * max(color, vec3<f32>(0.0));
    c = clamp(log2(max(c, vec3<f32>(1e-10))), vec3<f32>(minEv), vec3<f32>(maxEv));
    c = (c - vec3<f32>(minEv)) / (maxEv - minEv);
    c = agxContrast(c);
    c = outset * c;
    return clamp(pow(max(c, vec3<f32>(0.0)), vec3<f32>(2.2)), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn nprGraphic(colorIn : vec3<f32>) -> vec3<f32> {
    let color = max(colorIn, vec3<f32>(0.0));
    let peak = max(max(color.r, color.g), color.b);
    let mappedPeak = 1.0 - exp2(-peak * 1.6);
    let c = select(vec3<f32>(0.0), color * (mappedPeak / max(peak, 1e-5)), peak > 1e-5);
    let luma = dot(c, vec3<f32>(0.2126, 0.7152, 0.0722));
    return clamp(mix(vec3<f32>(luma), c, vec3<f32>(1.2)), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn linearToSrgb(cIn : vec3<f32>) -> vec3<f32> {
    let c = clamp(cIn, vec3<f32>(0.0), vec3<f32>(1.0));
    let lo = c * 12.92;
    let hi = 1.055 * pow(c, vec3<f32>(1.0 / 2.4)) - vec3<f32>(0.055);
    return select(hi, lo, c <= vec3<f32>(0.0031308));
}

@fragment
fn PostPS(input : VSOut) -> @location(0) vec4<f32> {
    let hdr = textureSample(hdrTexture, linearClamp, input.UV).rgb;
    var mapped : vec3<f32>;
    if ((postConst.Flags & 1u) != 0u) {
        mapped = clamp(hdr, vec3<f32>(0.0), vec3<f32>(1.0));
    } else {
        let exposed = hdr * postConst.Exposure;
        if (postConst.TonemapMode == 1u) {
            mapped = agx(exposed);
        } else if (postConst.TonemapMode == 2u) {
            mapped = nprGraphic(exposed);
        } else {
            mapped = acesFilm(exposed);
        }
        let centered = input.UV - vec2<f32>(0.5, 0.5);
        let vig = 1.0 - dot(centered, centered) * postConst.VignetteStrength;
        mapped = mapped * clamp(vig, 0.0, 1.0);
    }

    let srgb = linearToSrgb(mapped);
    return vec4<f32>(srgb, 1.0);
}
