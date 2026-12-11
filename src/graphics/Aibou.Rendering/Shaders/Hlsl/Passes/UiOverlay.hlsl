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