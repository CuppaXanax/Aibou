#pragma warning disable AIBOU084 // Built-in sprite shader annotations define stable resource binding contracts.
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Batched 2D sprite shader with per-batch sampler selection (linear/point × clamp/wrap/mirror).
/// </summary>
[AibouShader("AibouSprite", LogicalPath = "Passes/SpriteBatch")]
internal static partial class SpriteBatchShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static SpriteConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.TextureIndex")]
    private static GpuTexture2D<Float4> SpriteTexture;

    [ShaderBinding(1, 8, BindlessIndexField = "(Constants.SamplerMode >> 3) & 0x07ffffffu")]
    private static GpuTexture2D<Float4> PaletteTexture;

    [ShaderBinding(1, 3, Register = 0)]
    private static GpuSampler LinearWrap;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderBinding(1, 2, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    [ShaderBinding(1, 4, Register = 3, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointWrap;

    [ShaderBinding(1, 5, Register = 4)]
    private static GpuSampler LinearMirror;

    [ShaderBinding(1, 6, Register = 5, SamplerType = ShaderBindingSamplerType.NonFiltering)]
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
            UInt2 dimensions = SpriteTexture.GetDimensions();
            Int2 pixel = new Int2((int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.x * (float)dimensions.x), 0.0f, (float)dimensions.x - 1.0f),
                (int)ShaderMath.Clamp(ShaderMath.Floor(input.TexCoord.y * (float)dimensions.y), 0.0f, (float)dimensions.y - 1.0f));
            Float4 normalized = SpriteTexture.Load(new Int3(pixel.x, pixel.y, 0));
            uint index = (uint)ShaderMath.Clamp(ShaderMath.Floor(normalized.x * 255.0f + 0.5f), 0.0f, 255.0f);
            if (index == 0u && Constants.Index0Transparent != 0u)
            {
                return new Float4(0.0f);
            }

            uint cycleStart = Constants.PaletteCycleRange & 255u;
            uint cycleLength = Constants.PaletteCycleRange >> 8;
            if (cycleLength > 0u && index >= cycleStart && index < cycleStart + cycleLength)
            {
                index = cycleStart + ((index - cycleStart + Constants.PaletteIndexOffset) % cycleLength);
            }

            UInt2 paletteSize = PaletteTexture.GetDimensions();
            index = ShaderMath.Min(index, ShaderMath.Max(paletteSize.x, 1u) - 1u);
            int row = (int)ShaderMath.Min(Constants.PaletteRow, paletteSize.y - 1u);
            Float4 palette = PaletteTexture.Load(new Int3((int)index, row, 0));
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

    private static Float4 SampleSprite(GpuSampler sampler, Float2 uv) => SpriteTexture.SampleLevel(sampler, uv, 0.0f);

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
