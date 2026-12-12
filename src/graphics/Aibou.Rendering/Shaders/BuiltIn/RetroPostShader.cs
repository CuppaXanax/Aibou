using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.RetroShaderModule;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Opt-in RGB555 Bayer quantization and previous-frame soft glow.</summary>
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
            Float3 glow = SampleHistory(input.UV) * 0.5f
                + (SampleHistory(input.UV + texel * new Float2(-1.0f, 0.0f))
                + SampleHistory(input.UV + texel * new Float2(1.0f, 0.0f))
                + SampleHistory(input.UV + texel * new Float2(0.0f, -1.0f))
                + SampleHistory(input.UV + texel * new Float2(0.0f, 1.0f))) * 0.125f;
            color = ShaderMath.Lerp(color, glow, ShaderMath.Saturate(Constants.FeedbackStrength));
        }
        if (Constants.DitherLevels > 0.0f)
        {
            UInt2 dimensions = ShaderTarget.IsWgsl
                ? SceneTexture.GetDimensions()
                : BindlessTextures[ShaderMath.NonUniform(Constants.SceneTextureIndex)].GetDimensions();
            Float2 pixel = input.UV * new Float2((float)dimensions.x, (float)dimensions.y);
            color = ApplyOrderedBayer4x4Dither(color, pixel, Constants.DitherLevels);
        }
        return new Float4(color, 1.0f);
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
        /// <summary>Color quantization levels (31 for RGB555, zero to disable).</summary>
        public float DitherLevels;
        /// <summary>The temporal feedback strength.</summary>
        public float FeedbackStrength;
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
