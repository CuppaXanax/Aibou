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

@group(0) @binding(0) var<uniform> drawConst : DrawConstants;
@group(0) @binding(1) var<uniform> frameConst : FrameConstants;
@group(0) @binding(2) var<storage, read> currBones : array<mat4x4<f32>>;
@group(0) @binding(3) var<storage, read> prevBones : array<mat4x4<f32>>;

@group(1) @binding(0) var baseColorTex : texture_2d<f32>;
@group(1) @binding(1) var linearWrap : sampler;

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

    var color : vec3<f32>;
    if (drawConst.MaterialParams.x > 0.5) {
        let shift = drawConst.MaterialParams.w;
        let toony = clamp(drawConst.MToonParams.x, 0.01, 0.99);
        let litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL);
        let litCol = albedo.rgb * frameConst.LightColor.rgb * (frameConst.LightColor.w * 0.65);
        let shadeCol = drawConst.ShadeColor.rgb * albedo.rgb * 0.72;
        let rim = pow(1.0 - NdotV, max(1.0, drawConst.MToonParams.y));
        color = mix(shadeCol, litCol, litFactor) + drawConst.RimColor.rgb * rim * 0.35;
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
        let direct = (kD * albedo.rgb / 3.14159265 + specular) * frameConst.LightColor.rgb * frameConst.LightColor.w * max(NdotL, 0.0);

        let skyColor = vec3<f32>(0.28, 0.36, 0.52);
        let groundColor = vec3<f32>(0.16, 0.14, 0.14);
        let ambient = mix(groundColor, skyColor, N.y * 0.5 + 0.5) * albedo.rgb * (1.0 - metallic * 0.5);
        color = direct + ambient;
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
            color = color + (albedo.rgb / 3.14159265) * light.ColorAndIntensity.rgb * light.ColorAndIntensity.w * locNdotL * att;
        }
    }

    o.HdrColor = vec4<f32>(color, albedo.a);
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
