using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Edge-aware anti-aliasing over an already tone-mapped LDR scene texture.</summary>
[AibouShader(Name = "AibouFxaa", HlslPath = "Hlsl/Passes/Fxaa.hlsl", WgslPath = "Wgsl/Passes/Fxaa.wgsl")]
internal static partial class FxaaShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static FxaaConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> LdrTexture;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    /// <summary>Generates a full-screen triangle.</summary>
    /// <param name="vertexId">Vertex index.</param>
    /// <returns>Clip position and UV.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut FxaaVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        output.UV = uv;
        return output;
    }

    /// <summary>Filters the LDR neighborhood without re-evaluating the HDR post effects.</summary>
    /// <param name="input">Full-screen interpolants.</param>
    /// <returns>Display-encoded color.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 FxaaPS(VSOut input)
    {
        Float3 center = SampleLdr(input.UV);
        if (Constants.Enabled == 0u) return new Float4(center, 1.0f);
        UInt2 dimensions = ShaderTarget.IsWgsl ? LdrTexture.GetDimensions()
            : BindlessTextures[ShaderMath.NonUniform(Constants.LdrTextureIndex)].GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float3 nw = SampleLdr(input.UV + texel * new Float2(-1.0f, -1.0f));
        Float3 ne = SampleLdr(input.UV + texel * new Float2(1.0f, -1.0f));
        Float3 sw = SampleLdr(input.UV + texel * new Float2(-1.0f, 1.0f));
        Float3 se = SampleLdr(input.UV + texel);
        float c = Luma(center);
        float a = Luma(nw);
        float b = Luma(ne);
        float d = Luma(sw);
        float e = Luma(se);
        float lo = ShaderMath.Min(c, ShaderMath.Min(ShaderMath.Min(a, b), ShaderMath.Min(d, e)));
        float hi = ShaderMath.Max(c, ShaderMath.Max(ShaderMath.Max(a, b), ShaderMath.Max(d, e)));
        if (hi - lo < ShaderMath.Max(0.0312f, hi * 0.125f)) return new Float4(center, 1.0f);

        Float2 direction = new Float2(-((a + b) - (d + e)), (a + d) - (b + e));
        float reduction = ShaderMath.Max((a + b + d + e) * (0.25f * 0.0312f), 0.0078125f);
        float magnitude = ShaderMath.Min(ShaderMath.Abs(direction.x), ShaderMath.Abs(direction.y)) + reduction;
        direction = ShaderMath.Clamp(direction / magnitude, new Float2(-8.0f), new Float2(8.0f)) * texel;
        Float3 pair = (SampleLdr(input.UV + direction * (-1.0f / 6.0f)) +
                       SampleLdr(input.UV + direction * (1.0f / 6.0f))) * 0.5f;
        Float3 wider = pair * 0.5f +
            (SampleLdr(input.UV + direction * -0.5f) + SampleLdr(input.UV + direction * 0.5f)) * 0.25f;
        float wideLuma = Luma(wider);
        return new Float4(wideLuma < lo || wideLuma > hi ? pair : wider, 1.0f);
    }

    private static Float3 SampleLdr(Float2 uv) => ShaderTarget.IsWgsl
        ? LdrTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz
        : BindlessTextures[ShaderMath.NonUniform(Constants.LdrTextureIndex)].SampleLevel(LinearClamp, uv, 0.0f).xyz;

    private static float Luma(Float3 color) =>
        ShaderMath.Dot(color, new Float3(0.299f, 0.587f, 0.114f));

    /// <summary>Full-screen LDR filter constants.</summary>
    internal struct FxaaConstants
    {
        /// <summary>The source texture bindless index.</summary>
        public uint LdrTextureIndex;
        /// <summary>Whether to filter or simply copy the LDR source.</summary>
        public uint Enabled;
        /// <summary>Uniform alignment padding.</summary>
        public uint Padding0;
        /// <summary>Uniform alignment padding.</summary>
        public uint Padding1;
    }

    /// <summary>Full-screen triangle interpolants.</summary>
    internal struct VSOut
    {
        /// <summary>Clip-space position.</summary>
        [SvPosition] public Float4 Position;
        /// <summary>Texture coordinates.</summary>
        public Float2 UV;
    }
}
