using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Thresholded Karis downsampling and tent-filter additive upsampling for HDR bloom.</summary>
[AibouShader("AibouBloom", LogicalPath = "Passes/Bloom")]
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
        if (Constants.Mode != 1u)
        {
            Float3 a = Prefilter(Sample(input.UV + texel * new Float2(-2.0f, -2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 b = Prefilter(Sample(input.UV + texel * new Float2(0.0f, -2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 c = Prefilter(Sample(input.UV + texel * new Float2(2.0f, -2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 d = Prefilter(Sample(input.UV + texel * new Float2(-2.0f, 0.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 e = Prefilter(Sample(input.UV), Constants.Threshold, Constants.SoftKnee);
            Float3 f = Prefilter(Sample(input.UV + texel * new Float2(2.0f, 0.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 g = Prefilter(Sample(input.UV + texel * new Float2(-2.0f, 2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 h = Prefilter(Sample(input.UV + texel * new Float2(0.0f, 2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 i = Prefilter(Sample(input.UV + texel * new Float2(2.0f, 2.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 j = Prefilter(Sample(input.UV + texel * new Float2(-1.0f, -1.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 k = Prefilter(Sample(input.UV + texel * new Float2(1.0f, -1.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 l = Prefilter(Sample(input.UV + texel * new Float2(-1.0f, 1.0f)), Constants.Threshold, Constants.SoftKnee);
            Float3 m = Prefilter(Sample(input.UV + texel * new Float2(1.0f, 1.0f)), Constants.Threshold, Constants.SoftKnee);
            if (Constants.Mode == 0u)
            {
                Float3 q0 = (a + b + d + e) * 0.25f;
                Float3 q1 = (b + c + e + f) * 0.25f;
                Float3 q2 = (d + e + g + h) * 0.25f;
                Float3 q3 = (e + f + h + i) * 0.25f;
                Float3 q4 = (j + k + l + m) * 0.25f;
                float w0 = KarisWeight(q0);
                float w1 = KarisWeight(q1);
                float w2 = KarisWeight(q2);
                float w3 = KarisWeight(q3);
                float w4 = KarisWeight(q4);
                result = (q0 * w0 + q1 * w1 + q2 * w2 + q3 * w3 + q4 * (4.0f * w4))
                    / Max(w0 + w1 + w2 + w3 + 4.0f * w4, 1e-4f);
            }
            else
            {
                result = (a + c + g + i) * 0.03125f + (b + d + f + h) * 0.0625f
                    + e * 0.125f + (j + k + l + m) * 0.125f;
            }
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

    private static Float3 Prefilter(Float3 c, float threshold, float softKnee)
    {
        // Sanitize NaN/Inf from HDR sources so a single degenerate pixel never spreads into a black bloom tile.
        c = Min(Max(c, new Float3(0.0f)), new Float3(65504.0f));
        float brightness = Max(Max(c.x, c.y), c.z);
        float knee = Max(threshold * softKnee, 1e-5f);
        float soft = Clamp(brightness - threshold + knee, 0.0f, 2.0f * knee);
        soft = soft * soft / (4.0f * knee);
        return c * (Max(brightness - threshold, soft) / Max(brightness, 1e-4f));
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
        public float SoftKnee;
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
