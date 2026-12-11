// Precompiled WGSL twin for BuiltInShaders.LightingHlsl (WebGPU Fullscreen binding model)

struct LightingRootConstants {
    R0 : vec4<u32>,
    R1 : vec4<u32>,
    R2 : vec4<u32>,
    R3 : vec4<u32>,
    R4 : vec4<u32>,
    R5 : vec4<u32>,
    R6 : vec4<u32>,
    R7 : vec4<u32>,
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

@group(0) @binding(0) var<uniform> rc : LightingRootConstants;
@group(0) @binding(1) var<uniform> lightingConst : LightingConstants;

@group(1) @binding(0) var tex0 : texture_2d<f32>;
@group(1) @binding(1) var tex1 : texture_2d<f32>;
@group(1) @binding(2) var tex2 : texture_2d<f32>;
@group(1) @binding(3) var tex3 : texture_2d<f32>;
@group(1) @binding(4) var linearClamp : sampler;
@group(1) @binding(5) var linearWrap : sampler;

struct FullscreenVSOut {
    @builtin(position) Position : vec4<f32>,
    @location(0) UV : vec2<f32>,
};

@vertex
fn LightingVS(@builtin(vertex_index) vertexId : u32) -> FullscreenVSOut {
    var o : FullscreenVSOut;
    let uv = vec2<f32>(f32((vertexId << 1u) & 2u), f32(vertexId & 2u));
    o.Position = vec4<f32>(uv * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 1.0, 1.0);
    o.UV = uv;
    return o;
}

fn evalPerez(cosTheta : f32, gamma : f32, cosGamma : f32) -> vec3<f32> {
    let invCos = 1.0 / max(cosTheta, 0.01);
    let cg2 = cosGamma * cosGamma;
    return (vec3<f32>(1.0) + lightingConst.PerezA.xyz * exp(lightingConst.PerezB.xyz * invCos))
         * (vec3<f32>(1.0) + lightingConst.PerezC.xyz * exp(lightingConst.PerezD.xyz * gamma) + lightingConst.PerezE.xyz * cg2);
}

fn evalPreethamSky(dir : vec3<f32>) -> vec3<f32> {
    let scale = lightingConst.ZenithYxy.w;
    if (scale <= 0.0) {
        return vec3<f32>(0.0);
    }

    let d = normalize(dir);
    if (d.y < 0.0) {
        return lightingConst.GroundRadiance.rgb;
    }

    let cosTheta = max(d.y, 0.01);
    let cosGamma = clamp(dot(d, lightingConst.SunToward.xyz), -1.0, 1.0);
    let gamma = acos(cosGamma);
    let cosThetaS = clamp(lightingConst.SunToward.y, 0.008726535, 1.0);
    let thetaS = acos(cosThetaS);

    let fDir = evalPerez(cosTheta, gamma, cosGamma);
    let fZen = evalPerez(1.0, thetaS, cosThetaS);

    let Y = max(lightingConst.ZenithYxy.x * (fDir.x / max(fZen.x, 1e-4)), 0.0);
    let x = lightingConst.ZenithYxy.y * (fDir.y / max(fZen.y, 1e-4));
    let y = max(lightingConst.ZenithYxy.z * (fDir.z / max(fZen.z, 1e-4)), 1e-4);

    let X = (x / y) * Y;
    let Z = ((1.0 - x - y) / y) * Y;

    let rgb = vec3<f32>(
         3.2404542 * X - 1.5371385 * Y - 0.4985314 * Z,
        -0.9692660 * X + 1.8760108 * Y + 0.0415560 * Z,
         0.0556434 * X - 0.2040259 * Y + 1.0572252 * Z);
    return max(rgb, vec3<f32>(0.0)) * scale;
}

fn octDecode(uv : vec2<f32>) -> vec3<f32> {
    let f = uv * 2.0 - vec2<f32>(1.0);
    var n = vec3<f32>(f.x, 1.0 - abs(f.x) - abs(f.y), f.y);
    let t = clamp(-n.y, 0.0, 1.0);
    n.x = n.x + select(t, -t, n.x >= 0.0);
    n.z = n.z + select(t, -t, n.z >= 0.0);
    return normalize(n);
}

fn radicalInverseVdC(bitsIn : u32) -> f32 {
    var bits = (bitsIn << 16u) | (bitsIn >> 16u);
    bits = ((bits & 0x55555555u) << 1u) | ((bits & 0xAAAAAAAAu) >> 1u);
    bits = ((bits & 0x33333333u) << 2u) | ((bits & 0xCCCCCCCCu) >> 2u);
    bits = ((bits & 0x0F0F0F0Fu) << 4u) | ((bits & 0xF0F0F0F0u) >> 4u);
    bits = ((bits & 0x00FF00FFu) << 8u) | ((bits & 0xFF00FF00u) >> 8u);
    return f32(bits) * 2.3283064365386963e-10;
}

fn hammersley(i : u32, n : u32) -> vec2<f32> {
    return vec2<f32>(f32(i) / f32(n), radicalInverseVdC(i));
}

fn importanceSampleGgx(xi : vec2<f32>, N : vec3<f32>, roughness : f32) -> vec3<f32> {
    let a = roughness * roughness;
    let phi = 6.283185307 * xi.x;
    let cosTheta = sqrt((1.0 - xi.y) / max(1.0 + (a * a - 1.0) * xi.y, 1e-5));
    let sinTheta = sqrt(max(1.0 - cosTheta * cosTheta, 0.0));

    let H = vec3<f32>(cos(phi) * sinTheta, sin(phi) * sinTheta, cosTheta);
    let up = select(vec3<f32>(1.0, 0.0, 0.0), vec3<f32>(0.0, 1.0, 0.0), abs(N.y) < 0.999);
    let tangent = normalize(cross(up, N));
    let bitangent = cross(N, tangent);
    return normalize(tangent * H.x + bitangent * H.y + N * H.z);
}

@fragment
fn SkyPS(input : FullscreenVSOut) -> @location(0) vec4<f32> {
    let r0 = bitcast<vec4<f32>>(rc.R0);
    let r1 = bitcast<vec4<f32>>(rc.R1);
    let r2 = bitcast<vec4<f32>>(rc.R2);
    let r3 = bitcast<vec4<f32>>(rc.R3);
    let sunCol = bitcast<vec4<f32>>(rc.R4);

    let ndc = vec2<f32>(input.UV.x * 2.0 - 1.0, 1.0 - input.UV.y * 2.0);
    let pNear = ndc.x * r0 + ndc.y * r1 + r3;
    let pFar  = ndc.x * r0 + ndc.y * r1 + r2 + r3;
    let rayDir = normalize(pFar.xyz / pFar.w - pNear.xyz / pNear.w);

    var sky = evalPreethamSky(rayDir);
    let cosAng = dot(rayDir, lightingConst.SunToward.xyz);
    let disk = smoothstep(lightingConst.SunToward.w - 0.0001, lightingConst.SunToward.w + 0.00005, cosAng);
    sky = sky + vec3<f32>(sunCol.y, sunCol.z, sunCol.w) * disk * 6.0;
    return vec4<f32>(sky, 1.0);
}

@fragment
fn IblBakePS(input : FullscreenVSOut) -> @location(0) vec4<f32> {
    let sampleCount = max(rc.R0.z, 1u);
    let roughness = bitcast<f32>(rc.R1.x);
    let N = octDecode(input.UV);
    let V = N;

    if (roughness < 0.01) {
        return vec4<f32>(evalPreethamSky(N), 1.0);
    }

    var prefiltered = vec3<f32>(0.0);
    var totalWeight = 0.0;
    for (var i : u32 = 0u; i < sampleCount; i = i + 1u) {
        let xi = hammersley(i, sampleCount);
        let H = importanceSampleGgx(xi, N, roughness);
        let L = normalize(2.0 * dot(V, H) * H - V);
        let NdotL = max(dot(N, L), 0.0);
        if (NdotL > 0.0) {
            prefiltered = prefiltered + evalPreethamSky(L) * NdotL;
            totalWeight = totalWeight + NdotL;
        }
    }
    return vec4<f32>(prefiltered / max(totalWeight, 1e-4), 1.0);
}

@fragment
fn GtaoPS(input : FullscreenVSOut) -> @location(0) vec2<f32> {
    let frameIndex = rc.R0.y;
    let invHalfRes = vec2<f32>(bitcast<f32>(rc.R0.z), bitcast<f32>(rc.R0.w));
    let projInfo = bitcast<vec4<f32>>(rc.R1);
    let viewRow0 = bitcast<vec4<f32>>(rc.R2);
    let viewRow1 = bitcast<vec4<f32>>(rc.R3);
    let viewRow2 = bitcast<vec4<f32>>(rc.R4);
    let gtaoParams = bitcast<vec4<f32>>(rc.R5);

    let nd = textureSampleLevel(tex0, linearClamp, input.UV, 0.0);
    let centerDepth = nd.w;
    if (centerDepth <= 0.0001 || centerDepth > gtaoParams.z) {
        return vec2<f32>(1.0, centerDepth);
    }

    let Nw = normalize(nd.xyz);
    let Nv = normalize(vec3<f32>(dot(viewRow0.xyz, Nw), dot(viewRow1.xyz, Nw), dot(viewRow2.xyz, Nw)));
    let P = vec3<f32>(
        (input.UV.x * 2.0 - 1.0) * projInfo.x * centerDepth,
        (1.0 - input.UV.y * 2.0) * projInfo.y * centerDepth,
        -centerDepth);
    let V = normalize(-P);

    let worldRadius = gtaoParams.x;
    let screenRadiusPx = clamp((worldRadius * projInfo.z) / max(centerDepth, 0.05), 3.0, 48.0);
    let pxPos = floor(input.Position.xy);
    let noise = fract(52.9829189 * fract(dot(pxPos, vec2<f32>(0.06711056, 0.00583715))) + f32(frameIndex & 63u) * 0.61803399);

    var visibility = 0.0;
    for (var s : i32 = 0; s < 4; s = s + 1) {
        let phi = (f32(s) + noise) * (3.14159265 / 4.0);
        let dir = vec2<f32>(cos(phi), sin(phi));
        let sliceDir = vec3<f32>(dir.x, -dir.y, 0.0);
        let orthoDir = sliceDir - dot(sliceDir, V) * V;
        let axis = normalize(cross(sliceDir, V));
        let projN = Nv - axis * dot(Nv, axis);
        let projNLen = max(length(projN), 1e-4);
        let cosN = clamp(dot(projN / projNLen, V), -1.0, 1.0);
        let nAngle = sign(dot(orthoDir, projN)) * acos(cosN);

        var hMax0 = -1.0;
        var hMax1 = -1.0;
        for (var k : i32 = 1; k <= 4; k = k + 1) {
            let fracK = (f32(k) - 0.25) / 4.0;
            let off = dir * (fracK * screenRadiusPx) * invHalfRes;

            let uv0 = clamp(input.UV + off, vec2<f32>(0.0), vec2<f32>(1.0));
            let uv1 = clamp(input.UV - off, vec2<f32>(0.0), vec2<f32>(1.0));
            let d0 = textureSampleLevel(tex0, linearClamp, uv0, 0.0).w;
            let d1 = textureSampleLevel(tex0, linearClamp, uv1, 0.0).w;

            if (d0 > 0.0001) {
                let P0 = vec3<f32>((uv0.x * 2.0 - 1.0) * projInfo.x * d0, (1.0 - uv0.y * 2.0) * projInfo.y * d0, -d0);
                let diff = P0 - P;
                let dist = length(diff);
                let falloff = clamp((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01), 0.0, 1.0);
                let h = dot(diff / max(dist, 1e-4), V);
                hMax0 = max(hMax0, mix(-1.0, h, falloff));
            }
            if (d1 > 0.0001) {
                let P1 = vec3<f32>((uv1.x * 2.0 - 1.0) * projInfo.x * d1, (1.0 - uv1.y * 2.0) * projInfo.y * d1, -d1);
                let diff = P1 - P;
                let dist = length(diff);
                let falloff = clamp((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01), 0.0, 1.0);
                let h = dot(diff / max(dist, 1e-4), V);
                hMax1 = max(hMax1, mix(-1.0, h, falloff));
            }
        }

        let h0 = clamp(acos(clamp(hMax0, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
        let h1 = clamp(-acos(clamp(hMax1, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
        let arc = 0.25 * (-cos(2.0 * h0 - nAngle) + cosN + 2.0 * h0 * sin(nAngle))
                + 0.25 * (-cos(2.0 * h1 - nAngle) + cosN + 2.0 * h1 * sin(nAngle));
        visibility = visibility + projNLen * max(arc, 0.0);
    }

    let ao = pow(clamp(visibility / 4.0, 0.0, 1.0), gtaoParams.y);
    return vec2<f32>(ao, centerDepth);
}

@fragment
fn AoBlurPS(input : FullscreenVSOut) -> @location(0) vec2<f32> {
    let depthSigma = max(bitcast<f32>(rc.R0.y), 0.001);
    let invHalfRes = vec2<f32>(bitcast<f32>(rc.R0.z), bitcast<f32>(rc.R0.w));
    let center = textureSampleLevel(tex0, linearClamp, input.UV, 0.0).rg;
    let centerD = center.y;
    if (centerD <= 0.0001) {
        return vec2<f32>(1.0, 0.0);
    }

    var sumAo = 0.0;
    var sumW = 0.0;
    let invDepthDenom = 1.0 / max(centerD * depthSigma, 0.001);
    for (var y : i32 = -2; y <= 2; y = y + 1) {
        for (var x : i32 = -2; x <= 2; x = x + 1) {
            let uv = clamp(input.UV + vec2<f32>(f32(x), f32(y)) * invHalfRes, vec2<f32>(0.0), vec2<f32>(1.0));
            let s = textureSampleLevel(tex0, linearClamp, uv, 0.0).rg;
            let spatialW = exp(-0.5 * f32(x * x + y * y) / 2.25);
            let depthW = select(0.0, exp(-abs(s.y - centerD) * invDepthDenom), s.y > 0.0001);
            let w = spatialW * depthW;
            sumAo = sumAo + s.x * w;
            sumW = sumW + w;
        }
    }
    return vec2<f32>(sumAo / max(sumW, 1e-4), centerD);
}

@fragment
fn CompositePS(input : FullscreenVSOut) -> @location(0) vec4<f32> {
    let debugView = rc.R0.w;
    let flags = rc.R2.x;

    let indirect = textureSampleLevel(tex0, linearClamp, input.UV, 0.0);
    let aoSample = textureSampleLevel(tex1, linearClamp, input.UV, 0.0).rg;
    let nd = textureSampleLevel(tex2, linearClamp, input.UV, 0.0);
    let ao = select(1.0, aoSample.x, (flags & 1u) != 0u);

    if (debugView == 0u) {
        if (nd.w <= 0.0001) {
            return vec4<f32>(0.0, 0.0, 0.0, 0.0);
        }
        return vec4<f32>(indirect.rgb * ao, 0.0);
    }

    if (debugView == 1u) {
        if (nd.w <= 0.0001) { return vec4<f32>(0.0, 0.0, 0.0, 1.0); }
        if (nd.w < lightingConst.CascadeSplits.x) { return vec4<f32>(1.0, 0.15, 0.15, 1.0); }
        if (nd.w < lightingConst.CascadeSplits.y) { return vec4<f32>(0.15, 1.0, 0.15, 1.0); }
        if (nd.w < lightingConst.CascadeSplits.z) { return vec4<f32>(0.15, 0.35, 1.0, 1.0); }
        if (nd.w < lightingConst.CascadeSplits.w) { return vec4<f32>(1.0, 1.0, 1.0, 1.0); }
        return vec4<f32>(0.4, 0.4, 0.4, 1.0);
    }

    if (debugView == 2u) {
        let s = select(1.0, indirect.a, nd.w > 0.0001);
        return vec4<f32>(s, s, s, 1.0);
    }

    if (debugView == 3u) {
        let v = select(1.0, ao, nd.w > 0.0001);
        return vec4<f32>(v, v, v, 1.0);
    }

    if (debugView == 4u) {
        return vec4<f32>(indirect.rgb, 1.0);
    }

    if (debugView == 5u) {
        if (nd.w <= 0.0001) { return vec4<f32>(0.0, 0.0, 0.0, 1.0); }
        return vec4<f32>(normalize(nd.xyz) * 0.5 + vec3<f32>(0.5), 1.0);
    }

    return vec4<f32>(indirect.rgb * ao, 1.0);
}

fn hash23(pIn : vec3<u32>) -> vec2<f32> {
    var p = vec3<u32>(
        pIn.x * 374761393u + pIn.y * 668265263u + pIn.z * 2147483647u,
        pIn.x * 1274126177u + pIn.y * 374761393u + pIn.z * 668265263u,
        pIn.z);
    p = p ^ (p >> vec3<u32>(13u));
    p = p * 1274126177u;
    p = p ^ (p >> vec3<u32>(16u));
    return vec2<f32>(f32(p.x & 0xFFFFu), f32(p.y & 0xFFFFu)) / 65536.0;
}

@fragment
fn GiUpdatePS(input : FullscreenVSOut) -> @location(0) vec4<f32> {
    let prevAtlasIdx = rc.R0.x;
    let frameIndex = rc.R0.y;
    let samplesPerProbe = max(rc.R0.z, 1u);
    let flags = rc.R0.w;
    let hysteresis = bitcast<f32>(rc.R1.x);
    let sampleArea = bitcast<f32>(rc.R1.y);
    let minDist2 = max(bitcast<f32>(rc.R1.z), 0.01);
    let sunIntensity = bitcast<f32>(rc.R1.w);

    let tx = i32(input.Position.x);
    let ty = i32(input.Position.y);
    let dimX = i32(lightingConst.GiGridDims.x);
    let dimY = i32(lightingConst.GiGridDims.y);
    let dimZ = i32(lightingConst.GiGridDims.z);

    let i = tx / 3;
    let ch = tx - i * 3;
    let k = ty / max(dimY, 1);
    let j = ty - k * dimY;
    if (i >= dimX || j >= dimY || k >= dimZ) {
        return vec4<f32>(0.0);
    }

    let probePos = lightingConst.GiGridOrigin.xyz + vec3<f32>(f32(i), f32(j), f32(k)) * lightingConst.GiGridOrigin.w;

    var sh = vec4<f32>(0.0);
    let c0 = 0.28209479 * 3.14159265;
    let c1 = 0.48860251 * (2.0 * 3.14159265 / 3.0);

    for (var s : u32 = 0u; s < samplesPerProbe; s = s + 1u) {
        let gx = s & 7u;
        let gy = (s >> 3u) & 7u;
        let jitter = hash23(vec3<u32>(u32(tx) + gx * 17u, u32(ty) + gy * 31u, frameIndex + s));
        let uv = (vec2<f32>(f32(gx), f32(gy)) + jitter) * 0.125;

        let posS = textureSampleLevel(tex2, linearClamp, uv, 0.0);
        if (posS.w < 0.5) {
            continue;
        }

        let alb = textureSampleLevel(tex0, linearClamp, uv, 0.0).rgb;
        let nrm = normalize(textureSampleLevel(tex1, linearClamp, uv, 0.0).rgb * 2.0 - vec3<f32>(1.0));

        let toProbe = probePos - posS.xyz;
        let dist2 = dot(toProbe, toProbe);
        let dist = sqrt(max(dist2, 1e-6));
        let dir = toProbe / dist;

        let vplCos = max(dot(nrm, dir), 0.0);
        let nDotSun = max(dot(nrm, lightingConst.SunToward.xyz), 0.0);
        let formFactor = (vplCos * sampleArea) / max(dist2, minDist2);
        let chAlbedo = select(select(alb.b, alb.g, ch == 1), alb.r, ch == 0);
        let rad = min((chAlbedo / 3.14159265) * sunIntensity * nDotSun * formFactor, 8.0);

        let omegaIn = -dir;
        sh.x = sh.x + rad * c0;
        sh.y = sh.y + rad * c1 * omegaIn.y;
        sh.z = sh.z + rad * c1 * omegaIn.z;
        sh.w = sh.w + rad * c1 * omegaIn.x;
    }

    if ((flags & 1u) != 0u || prevAtlasIdx == 0xFFFFFFFFu) {
        return sh;
    }

    let prev = textureLoad(tex3, vec2<i32>(tx, ty), 0);
    return mix(prev, sh, hysteresis);
}
