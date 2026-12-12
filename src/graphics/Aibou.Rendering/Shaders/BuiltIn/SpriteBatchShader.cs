using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Batched 2D sprite shader with per-batch sampler selection (linear/point × clamp/wrap/mirror).
/// </summary>
[AibouShader(Name = "AibouSprite", HlslPath = BuiltInShaders.SpriteBatchHlslPath, WgslPath = "Wgsl/Passes/SpriteBatch.wgsl")]
internal static partial class SpriteBatchShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static SpriteConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> SpriteTexture;

    [HlslBinding(0)]
    [WgslBinding(1, 3)]
    private static GpuSampler LinearWrap;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    [HlslBinding(2)]
    [WgslBinding(1, 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    [HlslBinding(3)]
    [WgslBinding(1, 4, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointWrap;

    [HlslBinding(4)]
    [WgslBinding(1, 5)]
    private static GpuSampler LinearMirror;

    [HlslBinding(5)]
    [WgslBinding(1, 6, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointMirror;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut SpriteVS(VSIn input)
    {
        float ndcX = input.Position.x * Constants.InvWidth * 2.0f - 1.0f;
        float ndcY = 1.0f - input.Position.y * Constants.InvHeight * 2.0f;
        VSOut o;
        o.Position = new Float4(ndcX, ndcY, 0.0f, 1.0f);
        o.TexCoord = input.TexCoord;
        o.Color = input.Color;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 SpritePS(VSOut input)
    {
        Float4 texel;
        if (Constants.SamplerMode == 1u)
        {
            texel = SampleSprite(PointClamp, input.TexCoord);
        }
        else if (Constants.SamplerMode == 2u)
        {
            texel = SampleSprite(LinearWrap, input.TexCoord);
        }
        else if (Constants.SamplerMode == 3u)
        {
            texel = SampleSprite(PointWrap, input.TexCoord);
        }
        else if (Constants.SamplerMode == 4u)
        {
            texel = SampleSprite(LinearMirror, input.TexCoord);
        }
        else if (Constants.SamplerMode == 5u)
        {
            texel = SampleSprite(PointMirror, input.TexCoord);
        }
        else
        {
            texel = SampleSprite(LinearClamp, input.TexCoord);
        }

        return texel * input.Color;
    }

    private static Float4 SampleSprite(GpuSampler sampler, Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
        {
            return SpriteTexture.Sample(sampler, uv);
        }

        return BindlessTextures[ShaderMath.NonUniform(Constants.TextureIndex)].Sample(sampler, uv);
    }

    /// <summary>Per-batch sprite constants (matches <c>SpriteBatchPass</c> push data).</summary>
    internal struct SpriteConstants
    {
        public uint TextureIndex;
        public float InvWidth;
        public float InvHeight;
        public uint SamplerMode;
    }

    /// <summary>Sprite vertex layout.</summary>
    internal struct VSIn
    {
        [VertexInput("POSITION")]
        public Float2 Position;

        [VertexInput("TEXCOORD")]
        public Float2 TexCoord;

        [VertexInput("COLOR")]
        public Float4 Color;
    }

    /// <summary>Sprite vertex-to-pixel varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Position;

        public Float2 TexCoord;

        public Float4 Color;
    }
}
