// Precompiled WGSL twin for BuiltInShaders.MainSceneHlsl (WebGPU binding model)

struct DrawConstants {
    BaseColor : vec4<f32>,
    ShadeColor : vec4<f32>,
    MaterialParams : vec4<f32>,
    MToonParams : vec4<f32>,
    RimColor : vec4<f32>,
    BaseColorTexIdx : u32,
    Pad0 : u32,
    Pad1 : u32,
    Pad2 : u32,
};

struct LocalLightData {
    PositionAndRange : vec4<f32>,
    ColorAndIntensity : vec4<f32>,
    DirectionAndType : vec4<f32>,
    SpotAngles : vec4<f32>,
};

struct FrameConstants {
    ViewProj : mat4x4<f32>,
    PrevViewProj : mat4x4<f32>,
    LightViewProj : mat4x4<f32>,
    World : mat4x4<f32>,
    PrevWorld : mat4x4<f32>,
    CameraPos : vec4<f32>,
    LightDir : vec4<f32>,
    LightColor : vec4<f32>,
    LocalLightCounts : vec4<f32>,
    LocalLights : array<LocalLightData, 16>,
};

struct LightingConstants {
    CascadeViewProj : array<mat4x4<f32>, 4>,
    CascadeSplits : vec4<f32>,
    CascadeTexelWorldSize : vec4<f32>,
    ShadowParams : vec4<f32>,
    CameraForward : vec4<f32>,
    SkySh9 : array<vec4<f32>, 9>,
    PerezA : vec4<f32>,
    PerezB : vec4<f32>,
    PerezC : vec4<f32>,
    PerezD : vec4<f32>,
    PerezE : vec4<f32>,
    ZenithYxy : vec4<f32>,
    SunToward : vec4<f32>,
    GroundRadiance : vec4<f32>,
    SkyParams : vec4<f32>,
    GiGridOrigin : vec4<f32>,
    GiGridDims : vec4<f32>,
    TexIndices : vec4<u32>,
    RsmTexIndices : vec4<u32>,
};

@group(0) @binding(0) var<uniform> drawConst : DrawConstants;
@group(0) @binding(1) var<uniform> frameConst : FrameConstants;
@group(0) @binding(2) var<storage, read> currBones : array<mat4x4<f32>>;
@group(0) @binding(3) var<storage, read> prevBones : array<mat4x4<f32>>;
@group(0) @binding(4) var<uniform> lightingConst : LightingConstants;

@group(1) @binding(0) var baseColorTex : texture_2d<f32>;
@group(1) @binding(1) var linearWrap : sampler;

@group(2) @binding(0) var shadowMapTex : texture_depth_2d;
@group(2) @binding(1) var shadowSampler : sampler;
@group(2) @binding(2) var iblAtlasTex : texture_2d<f32>;
@group(2) @binding(3) var linearClamp : sampler;
@group(2) @binding(4) var giProbesTex : texture_2d<f32>;

struct VSInput {
    @location(0) Position : vec3<f32>,
    @location(1) Normal : vec3<f32>,
    @location(2) TexCoord : vec2<f32>,
    @location(3) Tangent : vec4<f32>,
    @location(4) Bones : vec4<u32>,
    @location(5) Weights : vec4<f32>,
};

struct VSOutput {
    @builtin(position) Position : vec4<f32>,
    @location(0) WorldPos : vec3<f32>,
    @location(1) WorldNormal : vec3<f32>,
    @location(2) TexCoord : vec2<f32>,
    @location(3) CurrClip : vec4<f32>,
    @location(4) PrevClip : vec4<f32>,
};

struct PSOutput {
    @location(0) HdrColor : vec4<f32>,
    @location(1) MotionVector : vec2<f32>,
    @location(2) IndirectColor : vec4<f32>,
    @location(3) NormalDepth : vec4<f32>,
};

struct RsmVSOutput {
    @builtin(position) Position : vec4<f32>,
    @location(0) WorldPos : vec3<f32>,
    @location(1) WorldNormal : vec3<f32>,
    @location(2) TexCoord : vec2<f32>,
};

struct RsmPSOutput {
    @location(0) Albedo : vec4<f32>,
    @location(1) Normal : vec4<f32>,
    @location(2) Position : vec4<f32>,
};

fn computeSkinCurr(b : vec4<u32>, w : vec4<f32>, boneCount : u32) -> mat4x4<f32> {
    if (boneCount == 0u) {
        return mat4x4<f32>(
            vec4<f32>(1.0, 0.0, 0.0, 0.0),
            vec4<f32>(0.0, 1.0, 0.0, 0.0),
            vec4<f32>(0.0, 0.0, 1.0, 0.0),
            vec4<f32>(0.0, 0.0, 0.0, 1.0));
    }
    let last = boneCount - 1u;
    return currBones[min(b.x, last)] * w.x
         + currBones[min(b.y, last)] * w.y
         + currBones[min(b.z, last)] * w.z
         + currBones[min(b.w, last)] * w.w;
}

fn computeSkinPrev(b : vec4<u32>, w : vec4<f32>, boneCount : u32) -> mat4x4<f32> {
    if (boneCount == 0u) {
        return mat4x4<f32>(
            vec4<f32>(1.0, 0.0, 0.0, 0.0),
            vec4<f32>(0.0, 1.0, 0.0, 0.0),
            vec4<f32>(0.0, 0.0, 1.0, 0.0),
            vec4<f32>(0.0, 0.0, 0.0, 1.0));
    }
    let last = boneCount - 1u;
    return prevBones[min(b.x, last)] * w.x
         + prevBones[min(b.y, last)] * w.y
         + prevBones[min(b.z, last)] * w.z
         + prevBones[min(b.w, last)] * w.w;
}

fn octEncode(nIn : vec3<f32>) -> vec2<f32> {
    var n = nIn / (abs(nIn.x) + abs(nIn.y) + abs(nIn.z));
    if (n.y < 0.0) {
        let sx = select(-1.0, 1.0, n.x >= 0.0);
        let sz = select(-1.0, 1.0, n.z >= 0.0);
        let ox = (1.0 - abs(n.z)) * sx;
        let oz = (1.0 - abs(n.x)) * sz;
        n.x = ox;
        n.z = oz;
    }
    return vec2<f32>(n.x, n.z) * 0.5 + vec2<f32>(0.5, 0.5);
}

fn evalSh9(n : vec3<f32>) -> vec3<f32> {
    let r =
        lightingConst.SkySh9[0].rgb * 0.28209479 +
        lightingConst.SkySh9[1].rgb * (0.48860251 * n.y) +
        lightingConst.SkySh9[2].rgb * (0.48860251 * n.z) +
        lightingConst.SkySh9[3].rgb * (0.48860251 * n.x) +
        lightingConst.SkySh9[4].rgb * (1.09254843 * n.x * n.y) +
        lightingConst.SkySh9[5].rgb * (1.09254843 * n.y * n.z) +
        lightingConst.SkySh9[6].rgb * (0.31539157 * (3.0 * n.z * n.z - 1.0)) +
        lightingConst.SkySh9[7].rgb * (1.09254843 * n.x * n.z) +
        lightingConst.SkySh9[8].rgb * (0.54627422 * (n.x * n.x - n.y * n.y));
    return max(r, vec3<f32>(0.0));
}

fn envBrdfApprox(roughness : f32, NdotV : f32) -> vec2<f32> {
    let c0 = vec4<f32>(-1.0, -0.0275, -0.572, 0.022);
    let c1 = vec4<f32>(1.0, 0.0425, 1.04, -0.04);
    let r = roughness * c0 + c1;
    let a004 = min(r.x * r.x, exp2(-9.28 * NdotV)) * r.x + r.y;
    return vec2<f32>(-1.04, 1.04) * a004 + r.zw;
}

fn sampleIblAtlas(reflDir : vec3<f32>, roughness : f32) -> vec3<f32> {
    if (lightingConst.TexIndices.y == 0xFFFFFFFFu) {
        return vec3<f32>(0.0);
    }
    let octUv = octEncode(normalize(reflDir));
    let inset = octUv * (62.0 / 64.0) + vec2<f32>(1.0 / 64.0);
    let maxMip = max(lightingConst.SkyParams.x - 1.0, 1.0);
    let fLevel = clamp(roughness * maxMip, 0.0, maxMip);
    let l0 = u32(floor(fLevel));
    let l1 = min(l0 + 1u, u32(maxMip));
    let fracL = fLevel - f32(l0);

    let uv0 = vec2<f32>((f32(l0) + inset.x) * 0.2, inset.y);
    let uv1 = vec2<f32>((f32(l1) + inset.x) * 0.2, inset.y);
    let c0 = textureSampleLevel(iblAtlasTex, linearClamp, uv0, 0.0).rgb;
    let c1 = textureSampleLevel(iblAtlasTex, linearClamp, uv1, 0.0).rgb;
    return mix(c0, c1, fracL);
}

fn sampleShadowCascade(worldPos : vec3<f32>, N : vec3<f32>, viewDepth : f32) -> f32 {
    if ((lightingConst.TexIndices.w & 1u) == 0u || lightingConst.TexIndices.x == 0xFFFFFFFFu) {
        return 1.0;
    }
    if (viewDepth >= lightingConst.CascadeSplits.w || viewDepth < 0.0) {
        return 1.0;
    }

    var c : u32 = 3u;
    var texelSize : f32 = lightingConst.CascadeTexelWorldSize.w;
    if (viewDepth < lightingConst.CascadeSplits.x) {
        c = 0u;
        texelSize = lightingConst.CascadeTexelWorldSize.x;
    } else if (viewDepth < lightingConst.CascadeSplits.y) {
        c = 1u;
        texelSize = lightingConst.CascadeTexelWorldSize.y;
    } else if (viewDepth < lightingConst.CascadeSplits.z) {
        c = 2u;
        texelSize = lightingConst.CascadeTexelWorldSize.z;
    }

    let biasedPos = worldPos + N * (texelSize * lightingConst.ShadowParams.w);
    let clip = vec4<f32>(biasedPos, 1.0) * lightingConst.CascadeViewProj[c];
    let ndc = clip.xyz / max(abs(clip.w), 1e-6);
    let tileUv = vec2<f32>(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
    if (tileUv.x < 0.002 || tileUv.x > 0.998 || tileUv.y < 0.002 || tileUv.y > 0.998 || ndc.z <= 0.0 || ndc.z >= 1.0) {
        return 1.0;
    }

    let atlasUv = (tileUv + vec2<f32>(f32(c & 1u), f32(c >> 1u))) * 0.5;
    let zRef = vec4<f32>(ndc.z - lightingConst.ShadowParams.z);
    let invAtlas = lightingConst.ShadowParams.y;

    let g0 = textureGather(shadowMapTex, shadowSampler, atlasUv + vec2<f32>(-0.5, -0.5) * invAtlas);
    let g1 = textureGather(shadowMapTex, shadowSampler, atlasUv + vec2<f32>( 0.5, -0.5) * invAtlas);
    let g2 = textureGather(shadowMapTex, shadowSampler, atlasUv + vec2<f32>(-0.5,  0.5) * invAtlas);
    let g3 = textureGather(shadowMapTex, shadowSampler, atlasUv + vec2<f32>( 0.5,  0.5) * invAtlas);

    let s = step(zRef, g0) + step(zRef, g1) + step(zRef, g2) + step(zRef, g3);
    return (s.x + s.y + s.z + s.w) * 0.0625;
}

fn sampleProbeGi(worldPos : vec3<f32>, N : vec3<f32>) -> vec3<f32> {
    if ((lightingConst.TexIndices.w & 4u) == 0u || lightingConst.TexIndices.z == 0xFFFFFFFFu) {
        return vec3<f32>(0.0);
    }
    let dimX = i32(lightingConst.GiGridDims.x);
    let dimY = i32(lightingConst.GiGridDims.y);
    let dimZ = i32(lightingConst.GiGridDims.z);
    if (dimX < 2 || dimY < 2 || dimZ < 2) {
        return vec3<f32>(0.0);
    }

    let biased = worldPos + N * (lightingConst.GiGridOrigin.w * 0.25);
    let g = (biased - lightingConst.GiGridOrigin.xyz) * lightingConst.GiGridDims.w;
    let clamped = clamp(g, vec3<f32>(0.0), vec3<f32>(f32(dimX) - 1.0001, f32(dimY) - 1.0001, f32(dimZ) - 1.0001));
    let baseIdx = vec3<i32>(floor(clamped));
    let f = clamped - vec3<f32>(baseIdx);

    var totalIrr = vec3<f32>(0.0);
    for (var dz : i32 = 0; dz < 2; dz = dz + 1) {
        let wz = select(f.z, 1.0 - f.z, dz == 0);
        let pk = min(baseIdx.z + dz, dimZ - 1);
        for (var dy : i32 = 0; dy < 2; dy = dy + 1) {
            let wy = select(f.y, 1.0 - f.y, dy == 0);
            let pj = min(baseIdx.y + dy, dimY - 1);
            let ty = pk * dimY + pj;
            for (var dx : i32 = 0; dx < 2; dx = dx + 1) {
                let wx = select(f.x, 1.0 - f.x, dx == 0);
                let w = wx * wy * wz;
                let pi = min(baseIdx.x + dx, dimX - 1);
                let txBase = pi * 3;
                let shR = textureLoad(giProbesTex, vec2<i32>(txBase + 0, ty), 0);
                let shG = textureLoad(giProbesTex, vec2<i32>(txBase + 1, ty), 0);
                let shB = textureLoad(giProbesTex, vec2<i32>(txBase + 2, ty), 0);
                let irr = vec3<f32>(
                    max(0.0, shR.x * 0.28209479 + (shR.y * N.y + shR.z * N.z + shR.w * N.x) * 0.48860251),
                    max(0.0, shG.x * 0.28209479 + (shG.y * N.y + shG.z * N.z + shG.w * N.x) * 0.48860251),
                    max(0.0, shB.x * 0.28209479 + (shB.y * N.y + shB.z * N.z + shB.w * N.x) * 0.48860251));
                totalIrr = totalIrr + irr * w;
            }
        }
    }
    return totalIrr;
}

@vertex
fn MainVS(input : VSInput) -> VSOutput {
    var o : VSOutput;
    let boneCount = u32(drawConst.MToonParams.w);
    let localPos = input.Position + input.Normal * (drawConst.MToonParams.z * 0.03);

    let skinCurr = computeSkinCurr(input.Bones, input.Weights, boneCount);
    let skinPrev = computeSkinPrev(input.Bones, input.Weights, boneCount);

    let skinnedPos = skinCurr * vec4<f32>(localPos, 1.0);
    let skinnedPrevPos = skinPrev * vec4<f32>(localPos, 1.0);
    let worldPos = skinnedPos * frameConst.World;
    let prevWorldPos = skinnedPrevPos * frameConst.PrevWorld;
    let skinnedNormal = (skinCurr * vec4<f32>(input.Normal, 0.0)).xyz;
    let worldNormal = normalize((vec4<f32>(skinnedNormal, 0.0) * frameConst.World).xyz);

    o.Position = worldPos * frameConst.ViewProj;
    o.WorldPos = worldPos.xyz;
    o.WorldNormal = worldNormal;
    o.TexCoord = input.TexCoord;
    o.CurrClip = o.Position;
    o.PrevClip = prevWorldPos * frameConst.PrevViewProj;
    return o;
}

@fragment
fn MainPS(input : VSOutput) -> PSOutput {
    var o : PSOutput;
    var albedo = drawConst.BaseColor;
    let texSample = textureSample(baseColorTex, linearWrap, input.TexCoord);
    if (drawConst.BaseColorTexIdx != 0xFFFFFFFFu) {
        albedo = vec4<f32>(
            albedo.rgb * pow(max(texSample.rgb, vec3<f32>(0.0)), vec3<f32>(2.2)),
            albedo.a * texSample.a);
    }
    if (drawConst.RimColor.w > 0.001 && albedo.a < drawConst.RimColor.w) {
        discard;
    }

    let N = normalize(input.WorldNormal);
    let V = normalize(frameConst.CameraPos.xyz - input.WorldPos);
    let L = normalize(-frameConst.LightDir.xyz);
    let H = normalize(V + L);

    let NdotL = dot(N, L);
    let NdotV = max(dot(N, V), 0.001);
    let NdotH = max(dot(N, H), 0.0);

    let viewDepth = max(dot(input.WorldPos - frameConst.CameraPos.xyz, lightingConst.CameraForward.xyz), 0.001);
    let shadowFactor = sampleShadowCascade(input.WorldPos, N, viewDepth);

    var directColor : vec3<f32>;
    var indirectColor = vec3<f32>(0.0);

    if (drawConst.MaterialParams.x > 0.5) {
        let shift = drawConst.MaterialParams.w;
        let toony = clamp(drawConst.MToonParams.x, 0.01, 0.99);
        let litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL) * shadowFactor;
        let litCol = albedo.rgb * frameConst.LightColor.rgb * (frameConst.LightColor.w * 0.65);
        let shadeCol = drawConst.ShadeColor.rgb * albedo.rgb * 0.72;
        let rim = pow(1.0 - NdotV, max(1.0, drawConst.MToonParams.y));
        directColor = mix(shadeCol, litCol, litFactor) + drawConst.RimColor.rgb * rim * 0.35;
    } else {
        let metallic = clamp(drawConst.MaterialParams.y, 0.0, 1.0);
        let roughness = clamp(drawConst.MaterialParams.z, 0.04, 1.0);
        let F0 = mix(vec3<f32>(0.04, 0.04, 0.04), albedo.rgb, metallic);
        let F = F0 + (vec3<f32>(1.0) - F0) * pow(1.0 - max(dot(H, V), 0.0), 5.0);

        let a = roughness * roughness;
        let a2 = a * a;
        let denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
        let D = a2 / max(3.14159265 * denom * denom, 0.0001);

        let k0 = roughness + 1.0;
        let k = (k0 * k0) / 8.0;
        let G = (NdotV / (NdotV * (1.0 - k) + k)) * (max(NdotL, 0.0) / (max(NdotL, 0.0) * (1.0 - k) + k));

        let specular = (D * G * F) / max(4.0 * NdotV * max(NdotL, 0.001), 0.001);
        let kD = (vec3<f32>(1.0) - F) * (1.0 - metallic);
        directColor = (kD * albedo.rgb / 3.14159265 + specular) * frameConst.LightColor.rgb * frameConst.LightColor.w * max(NdotL, 0.0) * shadowFactor;

        var diffuseIrr : vec3<f32>;
        if ((lightingConst.TexIndices.w & 2u) != 0u) {
            diffuseIrr = evalSh9(N);
        } else {
            let skyColor = vec3<f32>(0.28, 0.36, 0.52);
            let groundColor = vec3<f32>(0.16, 0.14, 0.14);
            diffuseIrr = mix(groundColor, skyColor, N.y * 0.5 + 0.5) * 3.14159265;
        }
        if ((lightingConst.TexIndices.w & 4u) != 0u) {
            diffuseIrr = diffuseIrr + sampleProbeGi(input.WorldPos, N) * lightingConst.SkyParams.z;
        }

        let kDIndirect = (vec3<f32>(1.0) - F0) * (1.0 - metallic);
        let diffuseIndirect = kDIndirect * (albedo.rgb / 3.14159265) * diffuseIrr;

        var specIndirect = vec3<f32>(0.0);
        if ((lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != 0xFFFFFFFFu) {
            let R = reflect(-V, N);
            let specEnv = sampleIblAtlas(R, roughness) * lightingConst.SkyParams.y;
            let brdf = envBrdfApprox(roughness, NdotV);
            specIndirect = specEnv * (F0 * brdf.x + vec3<f32>(brdf.y));
        }

        indirectColor = diffuseIndirect + specIndirect;
    }

    let localCount = min(u32(frameConst.LocalLightCounts.x), 16u);
    for (var i : u32 = 0u; i < localCount; i = i + 1u) {
        let light = frameConst.LocalLights[i];
        let toLight = light.PositionAndRange.xyz - input.WorldPos;
        let dist = length(toLight);
        let range = max(light.PositionAndRange.w, 0.001);
        if (dist < range) {
            let Lloc = toLight / max(dist, 0.0001);
            let ratio = dist / range;
            var att = clamp(1.0 - ratio * ratio, 0.0, 1.0);
            att = (att * att) / max(dist * dist + 1.0, 1.0);
            if (light.DirectionAndType.w > 0.5) {
                let spotCos = dot(-Lloc, normalize(light.DirectionAndType.xyz));
                att = att * smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            }
            let locNdotL = max(dot(N, Lloc), 0.0);
            directColor = directColor + (albedo.rgb / 3.14159265) * light.ColorAndIntensity.rgb * light.ColorAndIntensity.w * locNdotL * att;
        }
    }

    o.HdrColor = vec4<f32>(directColor, albedo.a);
    o.IndirectColor = vec4<f32>(indirectColor, shadowFactor);
    o.NormalDepth = vec4<f32>(N, viewDepth);

    if (frameConst.LocalLightCounts.y > 0.5) {
        o.MotionVector = vec2<f32>(0.0, 0.0);
    } else {
        let currNdc = input.CurrClip.xy / max(abs(input.CurrClip.w), 0.0001);
        let prevNdc = input.PrevClip.xy / max(abs(input.PrevClip.w), 0.0001);
        o.MotionVector = (currNdc - prevNdc) * 0.5;
    }
    return o;
}

@vertex
fn ShadowVS(input : VSInput) -> @builtin(position) vec4<f32> {
    let boneCount = u32(drawConst.MToonParams.w);
    let skinCurr = computeSkinCurr(input.Bones, input.Weights, boneCount);
    let worldPos = (skinCurr * vec4<f32>(input.Position, 1.0)) * frameConst.World;
    return worldPos * frameConst.LightViewProj;
}

@vertex
fn RsmVS(input : VSInput) -> RsmVSOutput {
    var o : RsmVSOutput;
    let boneCount = u32(drawConst.MToonParams.w);
    let skinCurr = computeSkinCurr(input.Bones, input.Weights, boneCount);
    let worldPos = (skinCurr * vec4<f32>(input.Position, 1.0)) * frameConst.World;
    let skinnedNormal = (skinCurr * vec4<f32>(input.Normal, 0.0)).xyz;
    let worldNormal = normalize((vec4<f32>(skinnedNormal, 0.0) * frameConst.World).xyz);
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
    let texSample = textureSample(baseColorTex, linearWrap, input.TexCoord);
    if (drawConst.BaseColorTexIdx != 0xFFFFFFFFu) {
        albedo = vec4<f32>(
            albedo.rgb * pow(max(texSample.rgb, vec3<f32>(0.0)), vec3<f32>(2.2)),
            albedo.a * texSample.a);
    }
    if (drawConst.RimColor.w > 0.001 && albedo.a < drawConst.RimColor.w) {
        discard;
    }
    o.Albedo = vec4<f32>(clamp(albedo.rgb, vec3<f32>(0.0), vec3<f32>(1.0)), 1.0);
    o.Normal = vec4<f32>(normalize(input.WorldNormal) * 0.5 + vec3<f32>(0.5), 1.0);
    o.Position = vec4<f32>(input.WorldPos, 1.0);
    return o;
}
