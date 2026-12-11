namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in HLSL (SM 6.0) shaders compiled via DXC:
/// 1. ShadowMap (skinned directional shadow map)
/// 2. MainScene (unified PBR metallic-roughness + VRM 1.0 MToon NPR + Motion Vectors MRT)
/// 3. PostProcess (bindless HDR ACES Filmic tone mapping + gamma + vignette)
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

    StructuredBuffer<float4x4> CurrBones : register(t0, space0);
    StructuredBuffer<float4x4> PrevBones : register(t1, space0);
    #ifdef AIBOU_WEBGPU
    Texture2D<float4> BaseColorTex : register(t0, space1);
    #else
    Texture2D<float4> BindlessTextures[] : register(t0, space1);
    #endif
    SamplerState LinearWrap : register(s0, space0);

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
        float4 HdrColor     : SV_TARGET0;
        float2 MotionVector : SV_TARGET1;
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
            // Convert sRGB texture sample to linear for HDR lighting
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

        float3 color;
        if (MaterialParams.x > 0.5)
        {
            // VRM 1.0 MToon NPR Shading Model
            float shift = MaterialParams.w;
            float toony = clamp(MToonParams.x, 0.01, 0.99);
            float litFactor = smoothstep(shift - (1.0 - toony), shift + (1.0 - toony), NdotL);
            float3 litCol = albedo.rgb * LightColor.rgb * (LightColor.w * 0.65);
            float3 shadeCol = ShadeColor.rgb * albedo.rgb * 0.72;
            float rim = pow(1.0 - NdotV, max(1.0, MToonParams.y));
            color = lerp(shadeCol, litCol, litFactor) + RimColor.rgb * rim * 0.35;
        }
        else
        {
            // PBR Metallic-Roughness (GGX + Schlick + Hemispheric IBL)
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
            float3 direct = (kD * albedo.rgb / 3.14159265 + specular) * LightColor.rgb * LightColor.w * max(NdotL, 0.0);

            // Hemispheric IBL approximation
            float3 skyColor = float3(0.28, 0.36, 0.52);
            float3 groundColor = float3(0.16, 0.14, 0.14);
            float3 ambient = lerp(groundColor, skyColor, N.y * 0.5 + 0.5) * albedo.rgb * (1.0 - metallic * 0.5);
            color = direct + ambient;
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
                color += (albedo.rgb / 3.14159265) * light.ColorAndIntensity.rgb * light.ColorAndIntensity.w * locNdotL * att;
            }
        }

        o.HdrColor = float4(color, albedo.a);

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
    """;

    public const string PostProcessHlsl = """
    cbuffer PostConstants : register(b0, space0)
    {
        uint HdrTextureIndex;
        float Exposure;
        float VignetteStrength;
        float TimeSeconds;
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
        float3 mapped = AcesFilm(hdr * Exposure);

        // Subtle vignette
        float2 centered = input.UV - 0.5;
        float vig = 1.0 - dot(centered, centered) * VignetteStrength;
        mapped *= saturate(vig);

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
