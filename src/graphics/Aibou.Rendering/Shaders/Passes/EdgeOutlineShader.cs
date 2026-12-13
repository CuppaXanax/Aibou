using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Detects normal and depth discontinuities with a full-screen Sobel kernel.
/// </summary>
[AibouShader("EdgeOutline", LogicalPath = "Passes/EdgeOutline")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1823:Avoid unused private fields", Justification = "Shader binding fields reserve explicit WGSL/HLSL bind-group layout slots for the shader source generator.")]
internal static partial class EdgeOutlineShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static OutlineConstants constants;

    [ConstantBuffer]
    [HlslBinding(2)]
    [WgslBinding(0, 1, HasDynamicOffset = true)]
    private static Modules.BindingsModule.LightingConstants lightingConst;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> textures;

    [WgslBinding(1, 0, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> normalDepth;

    [WgslBinding(1, 1, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> unusedTexture1;

    [WgslBinding(1, 2, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> unusedTexture2;

    [WgslBinding(1, 3, SampleType = ShaderBindingSampleType.UnfilterableFloat)]
    private static GpuTexture2D<Float4> unusedTexture3;

    [HlslBinding(1)]
    [WgslBinding(1, 4, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler linearClamp;

    [HlslBinding(0)]
    [WgslBinding(1, 5)]
    private static GpuSampler unusedLinearWrap;

    /// <summary>
    /// Builds a full-screen triangle.
    /// </summary>
    /// <param name="vertexId">The triangle vertex index.</param>
    /// <returns>Clip-space and texture coordinates.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    public static EdgeVertex EdgeOutlineVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        EdgeVertex output = default;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 1.0f, 1.0f);
        output.Uv = uv;
        return output;
    }

    private static Float4 ReadNormalDepth(Float2 uv)
    {
        if (ShaderTarget.IsWgsl)
            return normalDepth.SampleLevel(linearClamp, uv, 0.0f);
        return textures[NonUniform(constants.TextureIndex)].SampleLevel(linearClamp, uv, 0.0f);
    }

    /// <summary>
    /// Composites configurable ink where 3-by-3 normal or depth gradients cross their thresholds.
    /// </summary>
    /// <param name="input">The full-screen interpolants.</param>
    /// <returns>Ink color and blend coverage.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 EdgeOutlinePS(EdgeVertex input)
    {
        Float4 center = ReadNormalDepth(input.Uv);
        if (Dot(center.xyz, center.xyz) > 2.25f)
            return new Float4(constants.InkAndStrength.xyz, 0.0f);
        Float3 normalX = new Float3(0.0f);
        Float3 normalY = new Float3(0.0f);
        float depthX = 0.0f;
        float depthY = 0.0f;
        float nearestDepth = center.w > 0.0001f ? center.w : 1.0e30f;
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                Float2 uv = input.Uv + new Float2((float)x * constants.Parameters.z, (float)y * constants.Parameters.w);
                Float4 sample = ReadNormalDepth(uv);
                if (Dot(sample.xyz, sample.xyz) > 2.25f)
                    sample = center;
                if (sample.w > 0.0001f)
                    nearestDepth = Min(nearestDepth, sample.w);
                float wx = (float)x * (y == 0 ? 2.0f : 1.0f);
                float wy = (float)y * (x == 0 ? 2.0f : 1.0f);
                normalX += sample.xyz * wx;
                normalY += sample.xyz * wy;
                depthX += sample.w * wx;
                depthY += sample.w * wy;
            }
        }
        float normalEdge = Length(normalX) + Length(normalY);
        float depthEdge = (Abs(depthX) + Abs(depthY)) / Max(center.w, 0.001f);
        float edge = Max(
            Smoothstep(constants.Parameters.x, constants.Parameters.x * 2.0f, normalEdge),
            Smoothstep(constants.Parameters.y, constants.Parameters.y * 2.0f, depthEdge));
        float fog = constants.FogParams.y > constants.FogParams.x && nearestDepth < 1.0e30f
            ? Saturate((nearestDepth - constants.FogParams.x) /
                (constants.FogParams.y - constants.FogParams.x)) : 0.0f;
        return new Float4(Lerp(constants.InkAndStrength.xyz, constants.FogColor.xyz, fog),
            Saturate(edge * constants.InkAndStrength.w));
    }

    /// <summary>Full-screen triangle interpolants.</summary>
    internal struct EdgeVertex
    {
        /// <summary>Clip-space position.</summary>
        [SvPosition]
        public Float4 Position;

        /// <summary>Texture coordinate.</summary>
        public Float2 Uv;
    }

    /// <summary>Root constants for Sobel thresholds and input dimensions.</summary>
    internal struct OutlineConstants
    {
        /// <summary>RGB ink and strength.</summary>
        public Float4 InkAndStrength;

        /// <summary>Normal threshold, depth threshold, inverse width, inverse height.</summary>
        public Float4 Parameters;

        /// <summary>The bindless normal-depth texture index.</summary>
        public uint TextureIndex;

        /// <summary>Root constant alignment.</summary>
        public uint Padding0;

        /// <summary>Root constant alignment.</summary>
        public uint Padding1;

        /// <summary>Root constant alignment.</summary>
        public uint Padding2;

        /// <summary>Fog start and end depths.</summary>
        public Float4 FogParams;

        /// <summary>Fog target color.</summary>
        public Float4 FogColor;
    }
}
