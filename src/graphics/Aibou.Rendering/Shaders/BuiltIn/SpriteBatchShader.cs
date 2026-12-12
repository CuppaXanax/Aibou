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

    [WgslBinding(1, 8)]
    private static GpuTexture2D<Float4> PaletteTexture;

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
        if ((Constants.SamplerMode & 0x40000000u) != 0u)
        {
            UInt2 dimensions = ShaderTarget.IsWgsl ? SpriteTexture.GetDimensions()
                : BindlessTextures[ShaderMath.NonUniform(Constants.TextureIndex)].GetDimensions();
            Int2 pixel = new Int2((int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.x * (float)dimensions.x), 0.0f, (float)dimensions.x - 1.0f),
                (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.y * (float)dimensions.y), 0.0f, (float)dimensions.y - 1.0f));
            Float4 normalized = ShaderTarget.IsWgsl ? SpriteTexture.Load(new Int3(pixel.x, pixel.y, 0))
                : BindlessTextures[ShaderMath.NonUniform(Constants.TextureIndex)].Load(new Int3(pixel.x, pixel.y, 0));
            uint index = (uint)ShaderMath.Clamp(ShaderMath.Floor(normalized.x * 255.0f + 0.5f), 0.0f, 255.0f);
            if (index == 0u && Constants.Index0Transparent != 0u) return new Float4(0.0f);
            uint cycleStart = Constants.PaletteCycleRange & 255u;
            uint cycleLength = Constants.PaletteCycleRange >> 8;
            if (cycleLength > 0u && index >= cycleStart && index < cycleStart + cycleLength)
                index = cycleStart + ((index - cycleStart + Constants.PaletteIndexOffset) % cycleLength);
            uint paletteIndex = (Constants.SamplerMode >> 3) & 0x07ffffffu;
            UInt2 paletteSize = ShaderTarget.IsWgsl ? PaletteTexture.GetDimensions()
                : BindlessTextures[ShaderMath.NonUniform(paletteIndex)].GetDimensions();
            index = ShaderMath.Min(index, ShaderMath.Max(paletteSize.x, 1u) - 1u);
            int row = (int)ShaderMath.Min(Constants.PaletteRow, paletteSize.y - 1u);
            Float4 palette = ShaderTarget.IsWgsl ? PaletteTexture.Load(new Int3((int)index, row, 0))
                : BindlessTextures[ShaderMath.NonUniform(paletteIndex)].Load(new Int3((int)index, row, 0));
            return palette * input.Color;
        }
        Float4 texel;
        if ((Constants.SamplerMode & 7u) == 1u)
        {
            texel = SampleSprite(PointClamp, input.TexCoord);
        }
        else if ((Constants.SamplerMode & 7u) == 2u)
        {
            texel = SampleSprite(LinearWrap, input.TexCoord);
        }
        else if ((Constants.SamplerMode & 7u) == 3u)
        {
            texel = SampleSprite(PointWrap, input.TexCoord);
        }
        else if ((Constants.SamplerMode & 7u) == 4u)
        {
            texel = SampleSprite(LinearMirror, input.TexCoord);
        }
        else if ((Constants.SamplerMode & 7u) == 5u)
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
            return SpriteTexture.SampleLevel(sampler, uv, 0.0f);
        }

        return BindlessTextures[ShaderMath.NonUniform(Constants.TextureIndex)].SampleLevel(sampler, uv, 0.0f);
    }

    /// <summary>Per-batch sprite constants (matches <c>SpriteBatchPass</c> push data).</summary>
    internal struct SpriteConstants
    {
        public uint TextureIndex;
        public float InvWidth;
        public float InvHeight;
        public uint SamplerMode;
        public uint PaletteRow;
        public uint PaletteIndexOffset;
        public uint Index0Transparent;
        public uint PaletteCycleRange;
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
