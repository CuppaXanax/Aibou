namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in HLSL (SM 6.0) shaders compiled via DXC:
/// 1. MainScene (4-cascade CSM PCF, Preetham SH9 + octahedral IBL + SH-L1 probe GI, 4-MRT, RSM, skinned shadows)
/// 2. Lighting (Preetham physical sky, GGX IBL octahedral strip bake, half-res GTAO, bilateral AO blur, indirect composite + debug views, RSM probe GI update)
/// 3. PostProcess (bindless HDR ACES Filmic tone mapping + gamma + vignette + debug bypass)
/// 4. UiOverlay (2D screen-space UI)
/// </summary>
public static class BuiltInShaders
{
    public const string MainSceneHlsl = """
    cbuffer DrawConstants : register(b0, space0)
    {
        float4 BaseColor;
        float4 ShadeColor;
        float4 MaterialParams; // x=ShadingModel (0=PBR,1=MToon), y=Metallic, z=Roughness, w=MToonShift
        float4 MToonParams;    // x=Toony, y=RimPower, z=MorphWeight0, w=BoneCount
        float4 RimColor;       // xyz=RimColor, w=AlphaCutoff
        uint   BaseColorTexIdx;
        uint   Pad0;
        uint   Pad1;
        uint   Pad2;
    };

    struct LocalLightData
    {
        float4 PositionAndRange;
        float4 ColorAndIntensity;
        float4 DirectionAndType;
        float4 SpotAngles;
    };

    cbuffer FrameConstants : register(b1, space0)
    {
        float4x4 ViewProj;
        float4x4 PrevViewProj;
        float4x4 LightViewProj;
        float4x4 World;
        float4x4 PrevWorld;
        float4 CameraPos;
        float4 LightDir;
        float4 LightColor; // xyz=color, w=intensity
        float4 LocalLightCounts; // x=count, y=noMotionVectors
        LocalLightData LocalLights[16];
    };

    cbuffer LightingConstants : register(b2, space0)
    {
        float4x4 CascadeViewProj[4];
        float4   CascadeSplits;
        float4   CascadeTexelWorldSize;
        float4   ShadowParams;          // x=atlasSize, y=invAtlasSize, z=depthBias, w=normalOffsetScale
        float4   CameraForward;         // xyz=unit forward, w=cascadeBlendWidth
        float4   SkySh9[9];
        float4   PerezA;
        float4   PerezB;
        float4   PerezC;
        float4   PerezD;
        float4   PerezE;
        float4   ZenithYxy;             // xyz=zenith Yxy, w=radianceScale
        float4   SunToward;             // xyz=unit sun toward, w=cos(sunAngularRadius)
        float4   GroundRadiance;        // xyz=linear ground radiance
        float4   SkyParams;             // x=iblMipCount, y=iblIntensity, z=giIntensity, w=skyIntensity
        float4   GiGridOrigin;          // xyz=min, w=spacing
        float4   GiGridDims;            // xyz=dims, w=invSpacing
        uint4    TexIndices;            // x=shadowMap, y=iblAtlas, z=giProbes, w=featureFlags
        uint4    RsmTexIndices;         // x=rsmAlbedo, y=rsmNormal, z=rsmPosition, w=rsmSize
    };

    StructuredBuffer<float4x4> CurrBones : register(t0, space0);
    StructuredBuffer<float4x4> PrevBones : register(t1, space0);
    #ifdef AIBOU_WEBGPU
    Texture2D<float4> BaseColorTex : register(t0, space1);
    Texture2D<float>  ShadowMapTex : register(t0, space2);
    Texture2D<float4> IblAtlasTex  : register(t1, space2);
    Texture2D<float4> GiProbesTex  : register(t2, space2);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearWrap  : register(s0, space0);
    SamplerState LinearClamp : register(s1, space0);

    struct VSInput
    {
        float3 Position : POSITION;
        float3 Normal   : NORMAL;
        float2 TexCoord : TEXCOORD0;
        float4 Tangent  : TANGENT;
        uint4  Bones    : BLENDINDICES0;
        float4 Weights  : BLENDWEIGHT0;
    };

    struct VSOutput
    {
        float4 Position     : SV_POSITION;
        float3 WorldPos     : POSITION0;
        float3 WorldNormal  : NORMAL0;
        float2 TexCoord     : TEXCOORD0;
        float4 CurrClip     : TEXCOORD1;
        float4 PrevClip     : TEXCOORD2;
    };

    struct PSOutput
    {
        float4 HdrColor      : SV_TARGET0;
        float2 MotionVector  : SV_TARGET1;
        float4 IndirectColor : SV_TARGET2;
        float4 NormalDepth   : SV_TARGET3;
    };

    struct RsmVSOutput
    {
        float4 Position    : SV_POSITION;
        float3 WorldPos    : POSITION0;
        float3 WorldNormal : NORMAL0;
        float2 TexCoord    : TEXCOORD0;
    };

    struct RsmPSOutput
    {
        float4 Albedo   : SV_TARGET0;
        float4 Normal   : SV_TARGET1;
        float4 Position : SV_TARGET2;
    };

    float4x4 ComputeSkinMatrix(StructuredBuffer<float4x4> palette, uint4 b, float4 w, uint boneCount)
    {
        if (boneCount == 0)
            return float4x4(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1);

        float4x4 m = palette[min(b.x, boneCount - 1)] * w.x
                   + palette[min(b.y, boneCount - 1)] * w.y
                   + palette[min(b.z, boneCount - 1)] * w.z
                   + palette[min(b.w, boneCount - 1)] * w.w;
        return m;
    }

    float2 OctEncode(float3 n)
    {
        n /= (abs(n.x) + abs(n.y) + abs(n.z));
        if (n.y < 0.0)
        {
            float2 s = float2(n.x >= 0.0 ? 1.0 : -1.0, n.z >= 0.0 ? 1.0 : -1.0);
            n.xz = (1.0 - abs(n.zx)) * s;
        }
        return n.xz * 0.5 + 0.5;
    }

    float3 EvalSh9(float3 n)
    {
        float3 r =
            SkySh9[0].rgb * 0.28209479 +
            SkySh9[1].rgb * (0.48860251 * n.y) +
            SkySh9[2].rgb * (0.48860251 * n.z) +
            SkySh9[3].rgb * (0.48860251 * n.x) +
            SkySh9[4].rgb * (1.09254843 * n.x * n.y) +
            SkySh9[5].rgb * (1.09254843 * n.y * n.z) +
            SkySh9[6].rgb * (0.31539157 * (3.0 * n.z * n.z - 1.0)) +
            SkySh9[7].rgb * (1.09254843 * n.x * n.z) +
            SkySh9[8].rgb * (0.54627422 * (n.x * n.x - n.y * n.y));
        return max(r, 0.0);
    }

    float2 EnvBrdfApprox(float roughness, float NdotV)
    {
        const float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
        const float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
        float4 r = roughness * c0 + c1;
        float a004 = min(r.x * r.x, exp2(-9.28 * NdotV)) * r.x + r.y;
        return float2(-1.04, 1.04) * a004 + r.zw;
    }

    float3 SampleIblAtlas(float3 reflDir, float roughness)
    {
        if (TexIndices.y == 0xFFFFFFFFu) return float3(0.0, 0.0, 0.0);
        float2 octUv = OctEncode(normalize(reflDir));
        float2 inset = octUv * (62.0 / 64.0) + (1.0 / 64.0);
        float maxMip = max(SkyParams.x - 1.0, 1.0);
        float fLevel = clamp(roughness * maxMip, 0.0, maxMip);
        uint l0 = (uint)floor(fLevel);
        uint l1 = min(l0 + 1u, (uint)maxMip);
        float fracL = fLevel - float(l0);

        float2 uv0 = float2((float(l0) + inset.x) * 0.2, inset.y);
        float2 uv1 = float2((float(l1) + inset.x) * 0.2, inset.y);
        #ifdef AIBOU_WEBGPU
        float3 c0 = IblAtlasTex.SampleLevel(LinearClamp, uv0, 0.0).rgb;
        float3 c1 = IblAtlasTex.SampleLevel(LinearClamp, uv1, 0.0).rgb;
        #else
        Texture2D<float4> ibl = BindlessTextures[NonUniformResourceIndex(TexIndices.y)];
        float3 c0 = ibl.SampleLevel(LinearClamp, uv0, 0.0).rgb;
        float3 c1 = ibl.SampleLevel(LinearClamp, uv1, 0.0).rgb;
        #endif
        return lerp(c0, c1, fracL);
    }

    float SampleShadowCascade(float3 worldPos, float3 N, float viewDepth)
    {
        if ((TexIndices.w & 1u) == 0u || TexIndices.x == 0xFFFFFFFFu) return 1.0;
        if (viewDepth >= CascadeSplits.w || viewDepth < 0.0) return 1.0;

        uint c = 3u;
        if (viewDepth < CascadeSplits.x) c = 0u;
        else if (viewDepth < CascadeSplits.y) c = 1u;
        else if (viewDepth < CascadeSplits.z) c = 2u;

        float texelSize = (c == 0u) ? CascadeTexelWorldSize.x :
                          (c == 1u) ? CascadeTexelWorldSize.y :
                          (c == 2u) ? CascadeTexelWorldSize.z : CascadeTexelWorldSize.w;

        float3 biasedPos = worldPos + N * (texelSize * ShadowParams.w);
        float4 clip = mul(float4(biasedPos, 1.0), CascadeViewProj[c]);
        float3 ndc = clip.xyz / max(abs(clip.w), 1e-6);
        float2 tileUv = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
        if (tileUv.x < 0.002 || tileUv.x > 0.998 || tileUv.y < 0.002 || tileUv.y > 0.998 || ndc.z <= 0.0 || ndc.z >= 1.0)
        {
            return 1.0;
        }

        float2 atlasUv = (tileUv + float2(float(c & 1u), float(c >> 1u))) * 0.5;
        float zRef = ndc.z - ShadowParams.z;
        float invAtlas = ShadowParams.y;

        #ifdef AIBOU_WEBGPU
        float4 g0 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2(-0.5, -0.5) * invAtlas);
        float4 g1 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2( 0.5, -0.5) * invAtlas);
        float4 g2 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2(-0.5,  0.5) * invAtlas);
        float4 g3 = ShadowMapTex.GatherRed(LinearClamp, atlasUv + float2( 0.5,  0.5) * invAtlas);
        #else
        Texture2D<float4> sm = BindlessTextures[NonUniformResourceIndex(TexIndices.x)];
        float4 g0 = sm.GatherRed(LinearClamp, atlasUv + float2(-0.5, -0.5) * invAtlas);
        float4 g1 = sm.GatherRed(LinearClamp, atlasUv + float2( 0.5, -0.5) * invAtlas);
        float4 g2 = sm.GatherRed(LinearClamp, atlasUv + float2(-0.5,  0.5) * invAtlas);
        float4 g3 = sm.GatherRed(LinearClamp, atlasUv + float2( 0.5,  0.5) * invAtlas);
        #endif

        float4 s = step(zRef, g0) + step(zRef, g1) + step(zRef, g2) + step(zRef, g3);
        return (s.x + s.y + s.z + s.w) * 0.0625;
    }

    float3 SampleProbeGi(float3 worldPos, float3 N)
    {
        if ((TexIndices.w & 4u) == 0u || TexIndices.z == 0xFFFFFFFFu) return float3(0.0, 0.0, 0.0);
        int dimX = (int)GiGridDims.x;
        int dimY = (int)GiGridDims.y;
        int dimZ = (int)GiGridDims.z;
        if (dimX < 2 || dimY < 2 || dimZ < 2) return float3(0.0, 0.0, 0.0);

        float3 biased = worldPos + N * (GiGridOrigin.w * 0.25);
        float3 g = (biased - GiGridOrigin.xyz) * GiGridDims.w;
        float3 clamped = clamp(g, float3(0.0, 0.0, 0.0), float3(dimX - 1.0001, dimY - 1.0001, dimZ - 1.0001));
        int3 baseIdx = (int3)floor(clamped);
        float3 f = clamped - float3(baseIdx);

        float3 totalIrr = float3(0.0, 0.0, 0.0);
        #ifndef AIBOU_WEBGPU
        Texture2D<float4> probes = BindlessTextures[NonUniformResourceIndex(TexIndices.z)];
        #endif

        [unroll]
        for (int dz = 0; dz < 2; dz++)
        {
            float wz = (dz == 0) ? (1.0 - f.z) : f.z;
            int pk = min(baseIdx.z + dz, dimZ - 1);
            [unroll]
            for (int dy = 0; dy < 2; dy++)
            {
                float wy = (dy == 0) ? (1.0 - f.y) : f.y;
                int pj = min(baseIdx.y + dy, dimY - 1);
                int ty = pk * dimY + pj;
                [unroll]
                for (int dx = 0; dx < 2; dx++)
                {
                    float wx = (dx == 0) ? (1.0 - f.x) : f.x;
                    float w = wx * wy * wz;
                    int pi = min(baseIdx.x + dx, dimX - 1);
                    int txBase = pi * 3;
                    #ifdef AIBOU_WEBGPU
                    float4 shR = GiProbesTex.Load(int3(txBase + 0, ty, 0));
                    float4 shG = GiProbesTex.Load(int3(txBase + 1, ty, 0));
                    float4 shB = GiProbesTex.Load(int3(txBase + 2, ty, 0));
                    #else
                    float4 shR = probes.Load(int3(txBase + 0, ty, 0));
                    float4 shG = probes.Load(int3(txBase + 1, ty, 0));
                    float4 shB = probes.Load(int3(txBase + 2, ty, 0));
                    #endif
                    float3 irr;
                    irr.r = max(0.0, shR.x * 0.28209479 + (shR.y * N.y + shR.z * N.z + shR.w * N.x) * 0.48860251);
                    irr.g = max(0.0, shG.x * 0.28209479 + (shG.y * N.y + shG.z * N.z + shG.w * N.x) * 0.48860251);
                    irr.b = max(0.0, shB.x * 0.28209479 + (shB.y * N.y + shB.z * N.z + shB.w * N.x) * 0.48860251);
                    totalIrr += irr * w;
                }
            }
        }
        return totalIrr;
    }

    VSOutput MainVS(VSInput input)
    {
        VSOutput o;
        uint boneCount = (uint)MToonParams.w;
        float3 localPos = input.Position + input.Normal * (MToonParams.z * 0.03);

        float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, boneCount);
        float4x4 skinPrev = ComputeSkinMatrix(PrevBones, input.Bones, input.Weights, boneCount);

        float4 worldPos = mul(mul(skinCurr, float4(localPos, 1.0)), World);
        float4 prevWorldPos = mul(mul(skinPrev, float4(localPos, 1.0)), PrevWorld);
        float3 worldNormal = normalize(mul(mul((float3x3)skinCurr, input.Normal), (float3x3)World));

        o.Position = mul(worldPos, ViewProj);
        o.WorldPos = worldPos.xyz;
        o.WorldNormal = worldNormal;
        o.TexCoord = input.TexCoord;
        o.CurrClip = o.Position;
        o.PrevClip = mul(prevWorldPos, PrevViewProj);
        return o;
    }

    PSOutput MainPS(VSOutput input)
    {
        PSOutput o;
        float4 albedo = BaseColor;
        if (BaseColorTexIdx != 0xFFFFFFFFu)
        {
            #ifdef AIBOU_WEBGPU
            float4 texSample = BaseColorTex.Sample(LinearWrap, input.TexCoord);
            #else
            float4 texSample = BindlessTextures[NonUniformResourceIndex(BaseColorTexIdx)].Sample(LinearWrap, input.TexCoord);
            #endif
            albedo.rgb *= pow(max(texSample.rgb, 0.0), 2.2);
            albedo.a *= texSample.a;
        }
        if (RimColor.w > 0.001 && albedo.a < RimColor.w)
        {
            discard;
        }

        float3 N = normalize(input.WorldNormal);
        float3 V = normalize(CameraPos.xyz - input.WorldPos);
        float3 L = normalize(-LightDir.xyz);
        float3 H = normalize(V + L);

        float NdotL = dot(N, L);
        float NdotV = max(dot(N, V), 0.001);
        float NdotH = max(dot(N, H), 0.0);

        float viewDepth = max(dot(input.WorldPos - CameraPos.xyz, CameraForward.xyz), 0.001);
        float shadowFactor = SampleShadowCascade(input.WorldPos, N, viewDepth);

        float3 directColor;
        float3 indirectColor = float3(0.0, 0.0, 0.0);

        if (MaterialParams.x > 0.5)
        {
            // VRM 1.0 MToon NPR Shading Model
            float shift = MaterialParams.w;
            float toony = clamp(MToonParams.x, 0.01, 0.99);
            float litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL) * shadowFactor;
            float3 litCol = albedo.rgb * LightColor.rgb * (LightColor.w * 0.65);
            float3 shadeCol = ShadeColor.rgb * albedo.rgb * 0.72;
            float rim = pow(1.0 - NdotV, max(1.0, MToonParams.y));
            directColor = lerp(shadeCol, litCol, litFactor) + RimColor.rgb * rim * 0.35;
        }
        else
        {
            // PBR Metallic-Roughness (GGX + Schlick + CSM + SH9/IBL/ProbeGI)
            float metallic = saturate(MaterialParams.y);
            float roughness = clamp(MaterialParams.z, 0.04, 1.0);
            float3 F0 = lerp(float3(0.04, 0.04, 0.04), albedo.rgb, metallic);
            float3 F = F0 + (1.0 - F0) * pow(1.0 - max(dot(H, V), 0.0), 5.0);

            float a = roughness * roughness;
            float a2 = a * a;
            float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
            float D = a2 / max(3.14159265 * denom * denom, 0.0001);

            float k = (roughness + 1.0);
            k = (k * k) / 8.0;
            float G = (NdotV / (NdotV * (1.0 - k) + k)) * (max(NdotL, 0.0) / (max(NdotL, 0.0) * (1.0 - k) + k));

            float3 specular = (D * G * F) / max(4.0 * NdotV * max(NdotL, 0.001), 0.001);
            float3 kD = (1.0 - F) * (1.0 - metallic);
            directColor = (kD * albedo.rgb / 3.14159265 + specular) * LightColor.rgb * LightColor.w * max(NdotL, 0.0) * shadowFactor;

            // Indirect diffuse (SH9 sky or legacy hemisphere + SH-L1 probe GI)
            float3 diffuseIrr;
            if ((TexIndices.w & 2u) != 0u)
            {
                diffuseIrr = EvalSh9(N);
            }
            else
            {
                float3 skyColor = float3(0.28, 0.36, 0.52);
                float3 groundColor = float3(0.16, 0.14, 0.14);
                diffuseIrr = lerp(groundColor, skyColor, N.y * 0.5 + 0.5) * 3.14159265;
            }
            if ((TexIndices.w & 4u) != 0u)
            {
                diffuseIrr += SampleProbeGi(input.WorldPos, N) * SkyParams.z;
            }

            float3 kDIndirect = (1.0 - F0) * (1.0 - metallic);
            float3 diffuseIndirect = kDIndirect * (albedo.rgb / 3.14159265) * diffuseIrr;

            // Indirect specular (5-level octahedral IBL atlas + Karis env BRDF)
            float3 specIndirect = float3(0.0, 0.0, 0.0);
            if ((TexIndices.w & 2u) != 0u && TexIndices.y != 0xFFFFFFFFu)
            {
                float3 R = reflect(-V, N);
                float3 specEnv = SampleIblAtlas(R, roughness) * SkyParams.y;
                float2 brdf = EnvBrdfApprox(roughness, NdotV);
                specIndirect = specEnv * (F0 * brdf.x + brdf.y);
            }

            indirectColor = diffuseIndirect + specIndirect;
        }

        // Forward-shaded local point and spot lights (up to 16)
        uint localCount = min((uint)LocalLightCounts.x, 16u);
        for (uint li = 0u; li < localCount; li++)
        {
            LocalLightData light = LocalLights[li];
            float3 toLight = light.PositionAndRange.xyz - input.WorldPos;
            float dist = length(toLight);
            float range = max(light.PositionAndRange.w, 0.001);
            if (dist < range)
            {
                float3 Lloc = toLight / max(dist, 0.0001);
                float ratio = dist / range;
                float att = saturate(1.0 - ratio * ratio);
                att = (att * att) / max(dist * dist + 1.0, 1.0);
                if (light.DirectionAndType.w > 0.5)
                {
                    float spotCos = dot(-Lloc, normalize(light.DirectionAndType.xyz));
                    att *= smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
                }
                float locNdotL = max(dot(N, Lloc), 0.0);
                directColor += (albedo.rgb / 3.14159265) * light.ColorAndIntensity.rgb * light.ColorAndIntensity.w * locNdotL * att;
            }
        }

        o.HdrColor = float4(directColor, albedo.a);
        o.IndirectColor = float4(indirectColor, shadowFactor);
        o.NormalDepth = float4(N, viewDepth);

        if (LocalLightCounts.y > 0.5)
        {
            o.MotionVector = float2(0.0, 0.0);
        }
        else
        {
            float2 currNdc = input.CurrClip.xy / max(abs(input.CurrClip.w), 0.0001);
            float2 prevNdc = input.PrevClip.xy / max(abs(input.PrevClip.w), 0.0001);
            o.MotionVector = (currNdc - prevNdc) * 0.5;
        }
        return o;
    }

    float4 ShadowVS(VSInput input) : SV_POSITION
    {
        uint boneCount = (uint)MToonParams.w;
        float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, boneCount);
        float4 worldPos = mul(mul(skinCurr, float4(input.Position, 1.0)), World);
        return mul(worldPos, LightViewProj);
    }

    RsmVSOutput RsmVS(VSInput input)
    {
        RsmVSOutput o;
        uint boneCount = (uint)MToonParams.w;
        float4x4 skinCurr = ComputeSkinMatrix(CurrBones, input.Bones, input.Weights, boneCount);
        float4 worldPos = mul(mul(skinCurr, float4(input.Position, 1.0)), World);
        float3 worldNormal = normalize(mul(mul((float3x3)skinCurr, input.Normal), (float3x3)World));
        o.Position = mul(worldPos, LightViewProj);
        o.WorldPos = worldPos.xyz;
        o.WorldNormal = worldNormal;
        o.TexCoord = input.TexCoord;
        return o;
    }

    RsmPSOutput RsmPS(RsmVSOutput input)
    {
        RsmPSOutput o;
        float4 albedo = BaseColor;
        if (BaseColorTexIdx != 0xFFFFFFFFu)
        {
            #ifdef AIBOU_WEBGPU
            float4 texSample = BaseColorTex.Sample(LinearWrap, input.TexCoord);
            #else
            float4 texSample = BindlessTextures[NonUniformResourceIndex(BaseColorTexIdx)].Sample(LinearWrap, input.TexCoord);
            #endif
            albedo.rgb *= pow(max(texSample.rgb, 0.0), 2.2);
            albedo.a *= texSample.a;
        }
        if (RimColor.w > 0.001 && albedo.a < RimColor.w)
        {
            discard;
        }
        o.Albedo = float4(saturate(albedo.rgb), 1.0);
        o.Normal = float4(normalize(input.WorldNormal) * 0.5 + 0.5, 1.0);
        o.Position = float4(input.WorldPos, 1.0);
        return o;
    }
    """;

    public const string LightingHlsl = """
    cbuffer LightingRootConstants : register(b0, space0)
    {
        uint4 R0;
        uint4 R1;
        uint4 R2;
        uint4 R3;
        uint4 R4;
        uint4 R5;
        uint4 R6;
        uint4 R7;
    };

    cbuffer LightingConstants : register(b2, space0)
    {
        float4x4 CascadeViewProj[4];
        float4   CascadeSplits;
        float4   CascadeTexelWorldSize;
        float4   ShadowParams;
        float4   CameraForward;
        float4   SkySh9[9];
        float4   PerezA;
        float4   PerezB;
        float4   PerezC;
        float4   PerezD;
        float4   PerezE;
        float4   ZenithYxy;
        float4   SunToward;
        float4   GroundRadiance;
        float4   SkyParams;
        float4   GiGridOrigin;
        float4   GiGridDims;
        uint4    TexIndices;
        uint4    RsmTexIndices;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> Tex0 : register(t0, space1);
    Texture2D<float4> Tex1 : register(t1, space1);
    Texture2D<float4> Tex2 : register(t2, space1);
    Texture2D<float4> Tex3 : register(t3, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearWrap  : register(s0, space0);
    SamplerState LinearClamp : register(s1, space0);

    struct FullscreenVSOut
    {
        float4 Position : SV_POSITION;
        float2 UV       : TEXCOORD0;
    };

    FullscreenVSOut LightingVS(uint vertexId : SV_VertexID)
    {
        FullscreenVSOut o;
        float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
        o.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 1.0, 1.0);
        o.UV = uv;
        return o;
    }

    float3 EvalPerez(float cosTheta, float gamma, float cosGamma)
    {
        float invCos = 1.0 / max(cosTheta, 0.01);
        float cg2 = cosGamma * cosGamma;
        return (1.0 + PerezA.xyz * exp(PerezB.xyz * invCos))
             * (1.0 + PerezC.xyz * exp(PerezD.xyz * gamma) + PerezE.xyz * cg2);
    }

    float3 EvalPreethamSky(float3 dir)
    {
        float scale = ZenithYxy.w;
        if (scale <= 0.0) return float3(0.0, 0.0, 0.0);

        float3 d = normalize(dir);
        if (d.y < 0.0)
        {
            return GroundRadiance.rgb;
        }

        float cosTheta = max(d.y, 0.01);
        float cosGamma = clamp(dot(d, SunToward.xyz), -1.0, 1.0);
        float gamma = acos(cosGamma);
        float cosThetaS = clamp(SunToward.y, 0.008726535, 1.0);
        float thetaS = acos(cosThetaS);

        float3 fDir = EvalPerez(cosTheta, gamma, cosGamma);
        float3 fZen = EvalPerez(1.0, thetaS, cosThetaS);

        float Y = max(ZenithYxy.x * (fDir.x / max(fZen.x, 1e-4)), 0.0);
        float x = ZenithYxy.y * (fDir.y / max(fZen.y, 1e-4));
        float y = max(ZenithYxy.z * (fDir.z / max(fZen.z, 1e-4)), 1e-4);

        float X = (x / y) * Y;
        float Z = ((1.0 - x - y) / y) * Y;

        float3 rgb;
        rgb.r =  3.2404542 * X - 1.5371385 * Y - 0.4985314 * Z;
        rgb.g = -0.9692660 * X + 1.8760108 * Y + 0.0415560 * Z;
        rgb.b =  0.0556434 * X - 0.2040259 * Y + 1.0572252 * Z;
        return max(rgb, 0.0) * scale;
    }

    float3 OctDecode(float2 uv)
    {
        float2 f = uv * 2.0 - 1.0;
        float3 n = float3(f.x, 1.0 - abs(f.x) - abs(f.y), f.y);
        float t = saturate(-n.y);
        n.x += (n.x >= 0.0 ? -t : t);
        n.z += (n.z >= 0.0 ? -t : t);
        return normalize(n);
    }

    float RadicalInverseVdC(uint bits)
    {
        bits = (bits << 16u) | (bits >> 16u);
        bits = ((bits & 0x55555555u) << 1u) | ((bits & 0xAAAAAAAAu) >> 1u);
        bits = ((bits & 0x33333333u) << 2u) | ((bits & 0xCCCCCCCCu) >> 2u);
        bits = ((bits & 0x0F0F0F0Fu) << 4u) | ((bits & 0xF0F0F0F0u) >> 4u);
        bits = ((bits & 0x00FF00FFu) << 8u) | ((bits & 0xFF00FF00u) >> 8u);
        return float(bits) * 2.3283064365386963e-10;
    }

    float2 Hammersley(uint i, uint n)
    {
        return float2(float(i) / float(n), RadicalInverseVdC(i));
    }

    float3 ImportanceSampleGgx(float2 xi, float3 N, float roughness)
    {
        float a = roughness * roughness;
        float phi = 6.283185307 * xi.x;
        float cosTheta = sqrt((1.0 - xi.y) / max(1.0 + (a * a - 1.0) * xi.y, 1e-5));
        float sinTheta = sqrt(max(1.0 - cosTheta * cosTheta, 0.0));

        float3 H = float3(cos(phi) * sinTheta, sin(phi) * sinTheta, cosTheta);
        float3 up = abs(N.y) < 0.999 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
        float3 tangent = normalize(cross(up, N));
        float3 bitangent = cross(N, tangent);
        return normalize(tangent * H.x + bitangent * H.y + N * H.z);
    }

    float4 SkyPS(FullscreenVSOut input) : SV_TARGET0
    {
        float4 r0 = asfloat(R0);
        float4 r1 = asfloat(R1);
        float4 r2 = asfloat(R2);
        float4 r3 = asfloat(R3);
        float4 sunCol = asfloat(R4); // y=r, z=g, w=b

        float2 ndc = float2(input.UV.x * 2.0 - 1.0, 1.0 - input.UV.y * 2.0);
        float4 pNear = ndc.x * r0 + ndc.y * r1 + r3;
        float4 pFar  = ndc.x * r0 + ndc.y * r1 + r2 + r3;
        float3 rayDir = normalize(pFar.xyz / pFar.w - pNear.xyz / pNear.w);

        float3 sky = EvalPreethamSky(rayDir);
        float cosAng = dot(rayDir, SunToward.xyz);
        float disk = smoothstep(SunToward.w - 0.0001, SunToward.w + 0.00005, cosAng);
        sky += float3(sunCol.y, sunCol.z, sunCol.w) * disk * 6.0;
        return float4(sky, 1.0);
    }

    float4 IblBakePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint sampleCount = max(R0.z, 1u);
        float roughness = asfloat(R1.x);
        float3 N = OctDecode(input.UV);
        float3 V = N;

        if (roughness < 0.01)
        {
            return float4(EvalPreethamSky(N), 1.0);
        }

        float3 prefiltered = float3(0.0, 0.0, 0.0);
        float totalWeight = 0.0;
        for (uint i = 0u; i < sampleCount; i++)
        {
            float2 xi = Hammersley(i, sampleCount);
            float3 H = ImportanceSampleGgx(xi, N, roughness);
            float3 L = normalize(2.0 * dot(V, H) * H - V);
            float NdotL = max(dot(N, L), 0.0);
            if (NdotL > 0.0)
            {
                prefiltered += EvalPreethamSky(L) * NdotL;
                totalWeight += NdotL;
            }
        }
        return float4(prefiltered / max(totalWeight, 1e-4), 1.0);
    }

    float2 GtaoPS(FullscreenVSOut input) : SV_TARGET0
    {
        uint normalDepthIdx = R0.x;
        uint frameIndex = R0.y;
        float2 invHalfRes = float2(asfloat(R0.z), asfloat(R0.w));
        float4 projInfo = asfloat(R1);
        float4 viewRow0 = asfloat(R2);
        float4 viewRow1 = asfloat(R3);
        float4 viewRow2 = asfloat(R4);
        float4 gtaoParams = asfloat(R5); // x=radius, y=intensity, z=maxDist, w=falloff

        #ifdef AIBOU_WEBGPU
        float4 nd = Tex0.SampleLevel(LinearClamp, input.UV, 0.0);
        #else
        Texture2D<float4> ndTex = BindlessTextures[NonUniformResourceIndex(normalDepthIdx)];
        float4 nd = ndTex.SampleLevel(LinearClamp, input.UV, 0.0);
        #endif

        float centerDepth = nd.w;
        if (centerDepth <= 0.0001 || centerDepth > gtaoParams.z)
        {
            return float2(1.0, centerDepth);
        }

        float3 Nw = normalize(nd.xyz);
        float3 Nv = normalize(float3(dot(viewRow0.xyz, Nw), dot(viewRow1.xyz, Nw), dot(viewRow2.xyz, Nw)));
        float3 P = float3(
            (input.UV.x * 2.0 - 1.0) * projInfo.x * centerDepth,
            (1.0 - input.UV.y * 2.0) * projInfo.y * centerDepth,
            -centerDepth);
        float3 V = normalize(-P);

        float worldRadius = gtaoParams.x;
        float screenRadiusPx = clamp((worldRadius * projInfo.z) / max(centerDepth, 0.05), 3.0, 48.0);
        float2 pxPos = floor(input.Position.xy);
        float noise = frac(52.9829189 * frac(dot(pxPos, float2(0.06711056, 0.00583715))) + float(frameIndex & 63u) * 0.61803399);

        float visibility = 0.0;
        const int sliceCount = 4;
        const int stepCount = 4;
        for (int s = 0; s < sliceCount; s++)
        {
            float phi = (float(s) + noise) * (3.14159265 / float(sliceCount));
            float2 dir = float2(cos(phi), sin(phi));
            float3 sliceDir = float3(dir.x, -dir.y, 0.0);
            float3 orthoDir = sliceDir - dot(sliceDir, V) * V;
            float3 axis = normalize(cross(sliceDir, V));
            float3 projN = Nv - axis * dot(Nv, axis);
            float projNLen = max(length(projN), 1e-4);
            float cosN = clamp(dot(projN / projNLen, V), -1.0, 1.0);
            float nAngle = sign(dot(orthoDir, projN)) * acos(cosN);

            float hMax0 = -1.0;
            float hMax1 = -1.0;
            for (int k = 1; k <= stepCount; k++)
            {
                float fracK = (float(k) - 0.25) / float(stepCount);
                float2 off = dir * (fracK * screenRadiusPx) * invHalfRes;

                float2 uv0 = saturate(input.UV + off);
                float2 uv1 = saturate(input.UV - off);
                #ifdef AIBOU_WEBGPU
                float d0 = Tex0.SampleLevel(LinearClamp, uv0, 0.0).w;
                float d1 = Tex0.SampleLevel(LinearClamp, uv1, 0.0).w;
                #else
                float d0 = ndTex.SampleLevel(LinearClamp, uv0, 0.0).w;
                float d1 = ndTex.SampleLevel(LinearClamp, uv1, 0.0).w;
                #endif

                if (d0 > 0.0001)
                {
                    float3 P0 = float3((uv0.x * 2.0 - 1.0) * projInfo.x * d0, (1.0 - uv0.y * 2.0) * projInfo.y * d0, -d0);
                    float3 diff = P0 - P;
                    float dist = length(diff);
                    float falloff = saturate((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01));
                    float h = dot(diff / max(dist, 1e-4), V);
                    hMax0 = max(hMax0, lerp(-1.0, h, falloff));
                }
                if (d1 > 0.0001)
                {
                    float3 P1 = float3((uv1.x * 2.0 - 1.0) * projInfo.x * d1, (1.0 - uv1.y * 2.0) * projInfo.y * d1, -d1);
                    float3 diff = P1 - P;
                    float dist = length(diff);
                    float falloff = saturate((worldRadius - dist) / max(worldRadius * gtaoParams.w, 0.01));
                    float h = dot(diff / max(dist, 1e-4), V);
                    hMax1 = max(hMax1, lerp(-1.0, h, falloff));
                }
            }

            float h0 = clamp(acos(clamp(hMax0, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
            float h1 = clamp(-acos(clamp(hMax1, -1.0, 1.0)), nAngle - 1.5707963, nAngle + 1.5707963);
            float arc = 0.25 * (-cos(2.0 * h0 - nAngle) + cosN + 2.0 * h0 * sin(nAngle))
                      + 0.25 * (-cos(2.0 * h1 - nAngle) + cosN + 2.0 * h1 * sin(nAngle));
            visibility += projNLen * max(arc, 0.0);
        }

        float ao = saturate(visibility / float(sliceCount));
        ao = pow(ao, gtaoParams.y);
        return float2(ao, centerDepth);
    }

    float2 AoBlurPS(FullscreenVSOut input) : SV_TARGET0
    {
        uint aoRawIdx = R0.x;
        float depthSigma = max(asfloat(R0.y), 0.001);
        float2 invHalfRes = float2(asfloat(R0.z), asfloat(R0.w));

        #ifdef AIBOU_WEBGPU
        float2 center = Tex0.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        #else
        Texture2D<float4> aoTex = BindlessTextures[NonUniformResourceIndex(aoRawIdx)];
        float2 center = aoTex.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        #endif

        float centerD = center.y;
        if (centerD <= 0.0001)
        {
            return float2(1.0, 0.0);
        }

        float sumAo = 0.0;
        float sumW = 0.0;
        float invDepthDenom = 1.0 / max(centerD * depthSigma, 0.001);
        for (int y = -2; y <= 2; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                float2 uv = saturate(input.UV + float2(float(x), float(y)) * invHalfRes);
                #ifdef AIBOU_WEBGPU
                float2 s = Tex0.SampleLevel(LinearClamp, uv, 0.0).rg;
                #else
                float2 s = aoTex.SampleLevel(LinearClamp, uv, 0.0).rg;
                #endif
                float spatialW = exp(-0.5 * float(x * x + y * y) / 2.25);
                float depthW = (s.y > 0.0001) ? exp(-abs(s.y - centerD) * invDepthDenom) : 0.0;
                float w = spatialW * depthW;
                sumAo += s.x * w;
                sumW += w;
            }
        }
        return float2(sumAo / max(sumW, 1e-4), centerD);
    }

    float4 CompositePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint indirectIdx = R0.x;
        uint aoFinalIdx = R0.y;
        uint normalDepthIdx = R0.z;
        uint debugView = R0.w;
        uint flags = R2.x;

        #ifdef AIBOU_WEBGPU
        float4 indirect = Tex0.SampleLevel(LinearClamp, input.UV, 0.0);
        float2 aoSample = Tex1.SampleLevel(LinearClamp, input.UV, 0.0).rg;
        float4 nd = Tex2.SampleLevel(LinearClamp, input.UV, 0.0);
        #else
        float4 indirect = BindlessTextures[NonUniformResourceIndex(indirectIdx)].SampleLevel(LinearClamp, input.UV, 0.0);
        float2 aoSample = (aoFinalIdx != 0xFFFFFFFFu)
            ? BindlessTextures[NonUniformResourceIndex(aoFinalIdx)].SampleLevel(LinearClamp, input.UV, 0.0).rg
            : float2(1.0, 1.0);
        float4 nd = BindlessTextures[NonUniformResourceIndex(normalDepthIdx)].SampleLevel(LinearClamp, input.UV, 0.0);
        #endif

        float ao = ((flags & 1u) != 0u) ? aoSample.x : 1.0;

        if (debugView == 0u)
        {
            if (nd.w <= 0.0001)
            {
                return float4(0.0, 0.0, 0.0, 0.0);
            }
            return float4(indirect.rgb * ao, 0.0);
        }

        if (debugView == 1u)
        {
            if (nd.w <= 0.0001) return float4(0.0, 0.0, 0.0, 1.0);
            if (nd.w < CascadeSplits.x) return float4(1.0, 0.15, 0.15, 1.0);
            if (nd.w < CascadeSplits.y) return float4(0.15, 1.0, 0.15, 1.0);
            if (nd.w < CascadeSplits.z) return float4(0.15, 0.35, 1.0, 1.0);
            if (nd.w < CascadeSplits.w) return float4(1.0, 1.0, 1.0, 1.0);
            return float4(0.4, 0.4, 0.4, 1.0);
        }

        if (debugView == 2u)
        {
            float s = (nd.w > 0.0001) ? indirect.a : 1.0;
            return float4(s, s, s, 1.0);
        }

        if (debugView == 3u)
        {
            float v = (nd.w > 0.0001) ? ao : 1.0;
            return float4(v, v, v, 1.0);
        }

        if (debugView == 4u)
        {
            return float4(indirect.rgb, 1.0);
        }

        if (debugView == 5u)
        {
            if (nd.w <= 0.0001) return float4(0.0, 0.0, 0.0, 1.0);
            return float4(normalize(nd.xyz) * 0.5 + 0.5, 1.0);
        }

        return float4(indirect.rgb * ao, 1.0);
    }

    float2 Hash23(uint3 p)
    {
        p = uint3(p.x * 374761393u + p.y * 668265263u + p.z * 2147483647u,
                  p.x * 1274126177u + p.y * 374761393u + p.z * 668265263u,
                  p.z);
        p ^= (p >> 13u);
        p *= 1274126177u;
        p ^= (p >> 16u);
        return float2(p.x & 0xFFFFu, p.y & 0xFFFFu) / 65536.0;
    }

    float4 GiUpdatePS(FullscreenVSOut input) : SV_TARGET0
    {
        uint prevAtlasIdx = R0.x;
        uint frameIndex = R0.y;
        uint samplesPerProbe = max(R0.z, 1u);
        uint flags = R0.w;
        float hysteresis = asfloat(R1.x);
        float sampleArea = asfloat(R1.y);
        float minDist2 = max(asfloat(R1.z), 0.01);
        float sunIntensity = asfloat(R1.w);

        int tx = (int)input.Position.x;
        int ty = (int)input.Position.y;
        int dimX = (int)GiGridDims.x;
        int dimY = (int)GiGridDims.y;
        int dimZ = (int)GiGridDims.z;

        int i = tx / 3;
        int ch = tx - i * 3;
        int k = ty / max(dimY, 1);
        int j = ty - k * dimY;
        if (i >= dimX || j >= dimY || k >= dimZ)
        {
            return float4(0.0, 0.0, 0.0, 0.0);
        }

        float3 probePos = GiGridOrigin.xyz + float3(float(i), float(j), float(k)) * GiGridOrigin.w;

        #ifndef AIBOU_WEBGPU
        Texture2D<float4> rsmAlbedo = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.x)];
        Texture2D<float4> rsmNormal = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.y)];
        Texture2D<float4> rsmPos    = BindlessTextures[NonUniformResourceIndex(RsmTexIndices.z)];
        #endif

        float4 sh = float4(0.0, 0.0, 0.0, 0.0);
        const float c0 = 0.28209479 * 3.14159265;
        const float c1 = 0.48860251 * (2.0 * 3.14159265 / 3.0);

        for (uint s = 0u; s < samplesPerProbe; s++)
        {
            uint gx = s & 7u;
            uint gy = (s >> 3u) & 7u;
            float2 jitter = Hash23(uint3((uint)tx + gx * 17u, (uint)ty + gy * 31u, frameIndex + s));
            float2 uv = (float2(float(gx), float(gy)) + jitter) * 0.125;

            #ifdef AIBOU_WEBGPU
            float4 posS = Tex2.SampleLevel(LinearClamp, uv, 0.0);
            #else
            float4 posS = rsmPos.SampleLevel(LinearClamp, uv, 0.0);
            #endif
            if (posS.w < 0.5) continue;

            #ifdef AIBOU_WEBGPU
            float3 alb = Tex0.SampleLevel(LinearClamp, uv, 0.0).rgb;
            float3 nrm = normalize(Tex1.SampleLevel(LinearClamp, uv, 0.0).rgb * 2.0 - 1.0);
            #else
            float3 alb = rsmAlbedo.SampleLevel(LinearClamp, uv, 0.0).rgb;
            float3 nrm = normalize(rsmNormal.SampleLevel(LinearClamp, uv, 0.0).rgb * 2.0 - 1.0);
            #endif

            float3 toProbe = probePos - posS.xyz;
            float dist2 = dot(toProbe, toProbe);
            float dist = sqrt(max(dist2, 1e-6));
            float3 dir = toProbe / dist;

            float vplCos = max(dot(nrm, dir), 0.0);
            float nDotSun = max(dot(nrm, SunToward.xyz), 0.0);
            float formFactor = (vplCos * sampleArea) / max(dist2, minDist2);
            float chAlbedo = (ch == 0) ? alb.r : ((ch == 1) ? alb.g : alb.b);
            float rad = min((chAlbedo / 3.14159265) * sunIntensity * nDotSun * formFactor, 8.0);

            float3 omegaIn = -dir;
            sh.x += rad * c0;
            sh.y += rad * c1 * omegaIn.y;
            sh.z += rad * c1 * omegaIn.z;
            sh.w += rad * c1 * omegaIn.x;
        }

        if ((flags & 1u) != 0u || prevAtlasIdx == 0xFFFFFFFFu)
        {
            return sh;
        }

        #ifdef AIBOU_WEBGPU
        float4 prev = Tex3.Load(int3(tx, ty, 0));
        #else
        float4 prev = BindlessTextures[NonUniformResourceIndex(prevAtlasIdx)].Load(int3(tx, ty, 0));
        #endif
        return lerp(prev, sh, hysteresis);
    }
    """;

    public const string PostProcessHlsl = """
    cbuffer PostConstants : register(b0, space0)
    {
        uint  HdrTextureIndex;
        float Exposure;
        float VignetteStrength;
        float TimeSeconds;
        uint  Flags;
        uint  Pad0;
        uint  Pad1;
        uint  Pad2;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> HdrTexture : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearClamp : register(s1, space0);

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float2 UV       : TEXCOORD0;
    };

    VSOut PostVS(uint vertexId : SV_VertexID)
    {
        VSOut o;
        float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
        o.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
        o.UV = uv;
        return o;
    }

    float3 AcesFilm(float3 x)
    {
        const float a = 2.51;
        const float b = 0.03;
        const float c = 2.43;
        const float d = 0.59;
        const float e = 0.14;
        return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
    }

    float4 PostPS(VSOut input) : SV_TARGET0
    {
        #ifdef AIBOU_WEBGPU
        float3 hdr = HdrTexture.Sample(LinearClamp, input.UV).rgb;
        #else
        float3 hdr = BindlessTextures[NonUniformResourceIndex(HdrTextureIndex)].Sample(LinearClamp, input.UV).rgb;
        #endif

        float3 mapped;
        if ((Flags & 1u) != 0u)
        {
            mapped = saturate(hdr);
        }
        else
        {
            mapped = AcesFilm(hdr * Exposure);
            float2 centered = input.UV - 0.5;
            float vig = 1.0 - dot(centered, centered) * VignetteStrength;
            mapped *= saturate(vig);
        }

        // Linear -> sRGB approximation
        float3 srgb = pow(max(mapped, 0.0), 1.0 / 2.2);
        return float4(srgb, 1.0);
    }
    """;

    public const string UiOverlayHlsl = """
    cbuffer UiConstants : register(b0, space0)
    {
        uint  TextureIndex;
        float InvWidth;
        float InvHeight;
        uint  Pad;
    };

    #ifdef AIBOU_WEBGPU
    Texture2D<float4> UiTexture : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearClamp : register(s1, space0);

    struct VSIn
    {
        float2 Position : POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    struct VSOut
    {
        float4 Position : SV_POSITION;
        float2 TexCoord : TEXCOORD0;
        float4 Color    : COLOR0;
    };

    VSOut UiVS(VSIn input)
    {
        VSOut o;
        float ndcX = input.Position.x * InvWidth * 2.0 - 1.0;
        float ndcY = 1.0 - input.Position.y * InvHeight * 2.0;
        o.Position = float4(ndcX, ndcY, 0.0, 1.0);
        o.TexCoord = input.TexCoord;
        o.Color = input.Color;
        return o;
    }

    float4 UiPS(VSOut input) : SV_TARGET0
    {
        #ifdef AIBOU_WEBGPU
        float4 texel = UiTexture.Sample(LinearClamp, input.TexCoord);
        #else
        float4 texel = BindlessTextures[NonUniformResourceIndex(TextureIndex)].Sample(LinearClamp, input.TexCoord);
        #endif
        return texel * input.Color;
    }
    """;
}
