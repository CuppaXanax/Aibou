using System.Diagnostics.CodeAnalysis;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

[assembly: SuppressMessage("ApiDesign", "RS0016", Scope = "member", Target = "~P:Aibou.Rendering.Authoring.MaterialResources.Hlsl", Justification = "Generated multiline module source.")]
[assembly: SuppressMessage("ApiDesign", "RS0016", Scope = "member", Target = "~P:Aibou.Rendering.Authoring.MaterialResources.Wgsl", Justification = "Generated multiline module source.")]

namespace Aibou.Rendering.Authoring;

/// <summary>Bindless shader access to generated material layouts. Offsets are in bytes.</summary>
[ShaderModule("Aibou/MaterialResources", RequiredFeatures = ShaderFeature.BindlessResources)]
public static partial class MaterialResources
{
    [ShaderBinding(3, 0, Space = 4)]
    private static GpuBindlessArray<GpuStructuredBuffer<Float4>> ParameterRows;

    [ShaderBinding(3, 1, Space = 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> ParameterTextures;

    [ShaderBinding(2, 0, Register = 0)]
    private static GpuSampler MaterialLinearWrap;

    [ShaderBinding(2, 1, Register = 1)]
    private static GpuSampler MaterialLinearClamp;

    [ShaderBinding(2, 2, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler MaterialPointClamp;

    [ShaderBinding(2, 3, Register = 3, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler MaterialPointWrap;

    /// <summary>Loads one aligned field or matrix row. Use AsUInt for integer lanes.</summary>
    public static Float4 ReadRow(uint block, int offset) => ParameterRows[NonUniform(block)][(uint)offset / 16u];

    /// <summary>Loads an aligned row of a packed material buffer.</summary>
    public static Float4 ReadBufferRow(uint block, int offset, uint row)
    {
        Float4 descriptor = ReadRow(block, offset);
        return ParameterRows[NonUniform(AsUInt(descriptor.x))][row];
    }

    /// <summary>Samples a texture with an independent sampler field at an explicit mip level.</summary>
    public static Float4 SampleTexture(uint block, int textureOffset, int samplerOffset, Float2 uv, float lod)
    {
        uint textureIndex = AsUInt(ReadRow(block, textureOffset).x);
        Float4 policy = ReadRow(block, samplerOffset);
        bool clampUv = AsUInt(policy.x) != 0u;
        if (AsUInt(policy.y) != 0u)
        {
            if (clampUv)
            {
                return ParameterTextures[NonUniform(textureIndex)].SampleLevel(MaterialPointClamp, uv, lod);
            }
            return ParameterTextures[NonUniform(textureIndex)].SampleLevel(MaterialPointWrap, uv, lod);
        }
        if (clampUv)
        {
            return ParameterTextures[NonUniform(textureIndex)].SampleLevel(MaterialLinearClamp, uv, lod);
        }
        return ParameterTextures[NonUniform(textureIndex)].SampleLevel(MaterialLinearWrap, uv, lod);
    }
}
