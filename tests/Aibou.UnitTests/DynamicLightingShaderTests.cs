using Aibou.Rendering.Shaders;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicLightingShaderTests
{
    [Fact]
    public void DynamicLightingShader_GeneratesBindlessDesktopComputeShader()
    {
        GeneratedShaderModule module = DynamicLightingShader.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;

        Assert.Equal("AibouDynamicLighting", module.Name);
        Assert.Equal(ShaderTargets.Hlsl, module.Targets);
        Assert.Equal(ShaderFeature.BindlessResources, module.RequiredFeatures);
        Assert.Null(module.GetArtifact(ShaderLanguage.Wgsl));
        Assert.Contains(module.Entries, entry =>
            entry.Name == "DynamicLightingCS" && entry.Stage == ShaderStageKind.Compute);
        Assert.Contains("DynamicLightingCS", hlsl, StringComparison.Ordinal);
        Assert.Contains("[numthreads(8, 8, 1)]", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessBuffers_float4_space4", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessTextures", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessRwTextures_float4_space2", hlsl, StringComparison.Ordinal);
        foreach (string constant in new[]
        {
            "Width", "Height", "InputWidth", "InputHeight", "DataIndex",
            "NormalDepthIndex", "ResultIndex", "Intensity"
        })
        {
            Assert.Contains(constant, hlsl, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DynamicLightingShader_UpsamplesWithSurfaceRejectionAndPreservesHdrAlpha()
    {
        string hlsl = DynamicLightingShader.Module.GetArtifact(ShaderLanguage.Hlsl)!.Source;

        Assert.Contains("InputWidth", hlsl, StringComparison.Ordinal);
        Assert.Contains("InputHeight", hlsl, StringComparison.Ordinal);
        Assert.Contains("depthTolerance", hlsl, StringComparison.Ordinal);
        Assert.Contains("glassVisible", hlsl, StringComparison.Ordinal);
        Assert.Contains("targetIsSky", hlsl, StringComparison.Ordinal);
        Assert.Contains("normalMatches", hlsl, StringComparison.Ordinal);
        Assert.Contains("Saturate", hlsl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hdr.w", hlsl, StringComparison.Ordinal);
    }
}
