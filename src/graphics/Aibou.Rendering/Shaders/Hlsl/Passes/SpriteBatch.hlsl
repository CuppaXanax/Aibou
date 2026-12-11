cbuffer SpriteConstants : register(b0, space0)
{
    uint  TextureIndex;
    float InvWidth;
    float InvHeight;
    uint  SamplerMode;
};

#ifdef AIBOU_WEBGPU
Texture2D<float4> SpriteTexture : register(t0, space1);
#else
Texture2D<float4> BindlessTextures[] : register(t0, space1);
#endif
SamplerState LinearWrap  : register(s0, space0);
SamplerState LinearClamp : register(s1, space0);
SamplerState PointClamp  : register(s2, space0);
SamplerState PointWrap   : register(s3, space0);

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

VSOut SpriteVS(VSIn input)
{
    VSOut o;
    float ndcX = input.Position.x * InvWidth * 2.0 - 1.0;
    float ndcY = 1.0 - input.Position.y * InvHeight * 2.0;
    o.Position = float4(ndcX, ndcY, 0.0, 1.0);
    o.TexCoord = input.TexCoord;
    o.Color = input.Color;
    return o;
}

float4 SpritePS(VSOut input) : SV_TARGET0
{
    #ifdef AIBOU_WEBGPU
    Texture2D<float4> tex = SpriteTexture;
    #else
    Texture2D<float4> tex = BindlessTextures[NonUniformResourceIndex(TextureIndex)];
    #endif
    float4 texel;
    if (SamplerMode == 1u)
    {
        texel = tex.Sample(PointClamp, input.TexCoord);
    }
    else if (SamplerMode == 2u)
    {
        texel = tex.Sample(LinearWrap, input.TexCoord);
    }
    else if (SamplerMode == 3u)
    {
        texel = tex.Sample(PointWrap, input.TexCoord);
    }
    else
    {
        texel = tex.Sample(LinearClamp, input.TexCoord);
    }
    return texel * input.Color;
}