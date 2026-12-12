using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Opt-in additive HDR feedback glow using a pre-quantized previous frame.</summary>
[AibouShader(Name = "AibouRetroPost", HlslPath = "Hlsl/Passes/RetroPost.hlsl", WgslPath = "Wgsl/Passes/RetroPost.wgsl")]
internal static partial class RetroPostShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static RetroConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> SceneTexture;

    [WgslBinding(1, 7)]
    private static GpuTexture2D<Float4> HistoryTexture;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut RetroVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 RetroPS(VSOut input)
    {
        Float3 color;
        if (ShaderTarget.IsWgsl)
        {
            color = SceneTexture.Sample(LinearClamp, input.UV).xyz;
        }
        else
        {
            color = BindlessTextures[ShaderMath.NonUniform(Constants.SceneTextureIndex)].Sample(LinearClamp, input.UV).xyz;
        }
        if (Constants.FeedbackStrength > 0.0f)
        {
            UInt2 dimensions = ShaderTarget.IsWgsl
                ? HistoryTexture.GetDimensions()
                : BindlessTextures[ShaderMath.NonUniform(Constants.HistoryTextureIndex)].GetDimensions();
            Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
            Float3 glow = Bright(SampleHistory(input.UV), Constants.DitherLevels) * 0.5f
                + (Bright(SampleHistory(input.UV + texel * new Float2(-1.0f, 0.0f)), Constants.DitherLevels)
                + Bright(SampleHistory(input.UV + texel * new Float2(1.0f, 0.0f)), Constants.DitherLevels)
                + Bright(SampleHistory(input.UV + texel * new Float2(0.0f, -1.0f)), Constants.DitherLevels)
                + Bright(SampleHistory(input.UV + texel * new Float2(0.0f, 1.0f)), Constants.DitherLevels)) * 0.125f;
            color += glow * ShaderMath.Clamp(Constants.FeedbackStrength, 0.0f, 0.95f);
        }
        return new Float4(color, 1.0f);
    }

    private static Float3 Bright(Float3 color, float threshold)
    {
        float luminance = ShaderMath.Dot(color, new Float3(0.2126f, 0.7152f, 0.0722f));
        return color * (ShaderMath.Max(luminance - threshold, 0.0f) / ShaderMath.Max(luminance, 1e-4f));
    }

    private static Float3 SampleHistory(Float2 uv)
    {
        if (ShaderTarget.IsWgsl) return HistoryTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz;
        return BindlessTextures[ShaderMath.NonUniform(Constants.HistoryTextureIndex)].SampleLevel(LinearClamp, uv, 0.0f).xyz;
    }

    /// <summary>Per-draw retro post constants.</summary>
    internal struct RetroConstants
    {
        /// <summary>The HDR source bindless index.</summary>
        public uint SceneTextureIndex;
        /// <summary>The previous frame's bindless index.</summary>
        public uint HistoryTextureIndex;
        /// <summary>Bright-pass luminance threshold.</summary>
        public float DitherLevels;
        /// <summary>The temporal feedback strength.</summary>
        public float FeedbackStrength;
        /// <summary>The current frame index.</summary>
        public uint FrameIndex;
        /// <summary>Constant buffer padding.</summary>
        public uint Padding0;
        /// <summary>Constant buffer padding.</summary>
        public uint Padding1;
        /// <summary>Constant buffer padding.</summary>
        public uint Padding2;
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
