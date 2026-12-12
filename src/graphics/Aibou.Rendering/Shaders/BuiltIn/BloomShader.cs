using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Thresholded Karis downsampling and tent-filter additive upsampling for HDR bloom.</summary>
[AibouShader(Name = "AibouBloom", HlslPath = "Hlsl/Passes/Bloom.hlsl", WgslPath = "Wgsl/Passes/Bloom.wgsl")]
internal static partial class BloomShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static BloomConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> SourceTexture;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut BloomVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 BloomPS(VSOut input)
    {
        UInt2 dimensions = ShaderTarget.IsWgsl
            ? SourceTexture.GetDimensions()
            : BindlessTextures[NonUniform(Constants.SourceTextureIndex)].GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float3 result;
        if (Constants.Mode == 0u)
        {
            Float3 c0 = Prefilter(Sample(input.UV), Constants.Threshold);
            Float3 c1 = Prefilter(Sample(input.UV + texel * new Float2(-1.0f, -1.0f)), Constants.Threshold);
            Float3 c2 = Prefilter(Sample(input.UV + texel * new Float2(1.0f, -1.0f)), Constants.Threshold);
            Float3 c3 = Prefilter(Sample(input.UV + texel * new Float2(-1.0f, 1.0f)), Constants.Threshold);
            Float3 c4 = Prefilter(Sample(input.UV + texel), Constants.Threshold);
            float w0 = KarisWeight(c0);
            float w1 = KarisWeight(c1);
            float w2 = KarisWeight(c2);
            float w3 = KarisWeight(c3);
            float w4 = KarisWeight(c4);
            result = (c0 * w0 * 4.0f + c1 * w1 + c2 * w2 + c3 * w3 + c4 * w4)
                / Max(4.0f * w0 + w1 + w2 + w3 + w4, 1e-4f);
        }
        else
        {
            Float3 a = Sample(input.UV + texel * new Float2(-1.0f, -1.0f));
            Float3 b = Sample(input.UV + texel * new Float2(0.0f, -1.0f));
            Float3 c = Sample(input.UV + texel * new Float2(1.0f, -1.0f));
            Float3 d = Sample(input.UV + texel * new Float2(-1.0f, 0.0f));
            Float3 e = Sample(input.UV);
            Float3 f = Sample(input.UV + texel * new Float2(1.0f, 0.0f));
            Float3 g = Sample(input.UV + texel * new Float2(-1.0f, 1.0f));
            Float3 h = Sample(input.UV + texel * new Float2(0.0f, 1.0f));
            Float3 i = Sample(input.UV + texel);
            result = (a + c + g + i + (b + d + f + h) * 2.0f + e * 4.0f) * (1.0f / 16.0f);
        }
        return new Float4(result, 1.0f);
    }

    private static Float3 Sample(Float2 uv)
    {
        if (ShaderTarget.IsWgsl) return SourceTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz;
        return BindlessTextures[NonUniform(Constants.SourceTextureIndex)].SampleLevel(LinearClamp, uv, 0.0f).xyz;
    }

    private static Float3 Prefilter(Float3 c, float threshold)
    {
        float brightness = Max(Max(c.x, c.y), c.z);
        return c * (Max(brightness - threshold, 0.0f) / Max(brightness, 1e-4f));
    }

    private static float KarisWeight(Float3 c) => 1.0f / (1.0f + Dot(c, new Float3(0.2126f, 0.7152f, 0.0722f)));

    /// <summary>Per-draw constants shared by both bloom directions.</summary>
    internal struct BloomConstants
    {
        /// <summary>The source texture bindless index.</summary>
        public uint SourceTextureIndex;
        /// <summary>The HDR bright-pass cutoff.</summary>
        public float Threshold;
        /// <summary>Zero for downsample, one for tent upsample.</summary>
        public uint Mode;
        /// <summary>Constant buffer padding.</summary>
        public uint Pad;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        /// <summary>Clip-space position.</summary>
        [SvPosition] public Float4 Position;
        /// <summary>Source UV.</summary>
        public Float2 UV;
    }
}
