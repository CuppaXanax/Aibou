cbuffer PostConstants : register(b0, space0)
{
    uint  HdrTextureIndex;
    float Exposure;
    float VignetteStrength;
    float TimeSeconds;
    uint  Flags;
    uint  TonemapMode;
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

float3 AgxContrast(float3 x)
{
    float3 x2 = x * x;
    float3 x4 = x2 * x2;
    return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - 0.00232;
}

float3 AgX(float3 color)
{
    const float3x3 inset = float3x3(
        0.842479062253094, 0.0423282422610123, 0.0423756549057051,
        0.0784335999999992, 0.878468636469772, 0.0784336,
        0.0792237451477643, 0.0791661274605434, 0.879142973793104);
    const float3x3 outset = float3x3(
        1.19687900512017, -0.0528968517574562, -0.0529716355144438,
        -0.0980208811401368, 1.15190312990417, -0.0980434501171241,
        -0.0990297440797205, -0.0989611768448433, 1.15107367264116);
    const float minEv = -12.47393;
    const float maxEv = 4.026069;

    float3 c = mul(max(color, 0.0), inset);
    c = clamp(log2(max(c, 1e-10)), minEv, maxEv);
    c = (c - minEv) / (maxEv - minEv);
    c = AgxContrast(c);
    c = mul(c, outset);
    return saturate(pow(max(c, 0.0), 2.2));
}

float3 NprGraphic(float3 color)
{
    color = max(color, 0.0);
    float peak = max(max(color.r, color.g), color.b);
    float mappedPeak = 1.0 - exp2(-peak * 1.6);
    float3 c = peak > 1e-5 ? color * (mappedPeak / peak) : float3(0.0, 0.0, 0.0);
    float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
    return saturate(lerp(float3(luma, luma, luma), c, 1.2));
}

float3 LinearToSrgb(float3 c)
{
    c = saturate(c);
    float3 lo = c * 12.92;
    float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
    return lerp(hi, lo, step(c, 0.0031308));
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
        float3 exposed = hdr * Exposure;
        if (TonemapMode == 1u)
        {
            mapped = AgX(exposed);
        }
        else if (TonemapMode == 2u)
        {
            mapped = NprGraphic(exposed);
        }
        else
        {
            mapped = AcesFilm(exposed);
        }
        float2 centered = input.UV - 0.5;
        float vig = 1.0 - dot(centered, centered) * VignetteStrength;
        mapped *= saturate(vig);
    }

    float3 srgb = LinearToSrgb(mapped);
    return float4(srgb, 1.0);
}