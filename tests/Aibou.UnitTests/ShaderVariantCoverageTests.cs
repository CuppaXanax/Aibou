using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderVariantCoverageTests
{
    [Fact]
    public void ShaderArchiveConfiguration_MatchesCookedOptionsAndCapabilityTier()
    {
        IReadOnlyDictionary<string, string> options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["enableSky"] = "false",
            ["useDefault3DPasses"] = "false"
        };
        ShaderVariantArchiveMetadata metadata = new(
            "Shaders.aiboushaders",
            options,
            [new ShaderVariantCapabilityTier("webgpu", false, false, false)]);
        ShaderVariantArchive archive = ShaderVariantArchive.Capture(
            "wgsl",
            new PrecompiledWgslShaderCompiler(),
            metadata);
        archive.Compile(new ShaderCompileRequest("main", "@vertex fn Main() {}", "Main", ShaderStage.Vertex));

        ShaderVariantArchive opened = ShaderVariantArchive.Open("wgsl", archive.ToArray());
        opened.VerifyRuntimeConfiguration(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["useDefault3DPasses"] = "false",
                ["enableSky"] = "false"
            },
            new ShaderVariantCapabilityTier("runtime", false, false, false));
    }

    [Fact]
    public void ShaderArchiveConfiguration_ReportsMismatchedRendererOptionAndConfigPath()
    {
        ShaderVariantArchiveMetadata metadata = new(
            "Shaders.aiboushaders",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["enableSky"] = "false"
            },
            [new ShaderVariantCapabilityTier("webgpu", false, false, false)]);
        ShaderVariantArchive archive = ShaderVariantArchive.Capture(
            "wgsl",
            new PrecompiledWgslShaderCompiler(),
            metadata);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            archive.VerifyRuntimeConfiguration(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["enableSky"] = "true"
                },
                new ShaderVariantCapabilityTier("runtime", false, false, false)));

        Assert.Contains("enableSky", error.Message);
        Assert.Contains(@"Content\Shaders.aiboushaders", error.Message);
    }

    [Fact]
    public void ShaderArchiveConfiguration_RejectsUncoveredRuntimeCapabilityTier()
    {
        ShaderVariantArchive archive = ShaderVariantArchive.Capture(
            "wgsl",
            new PrecompiledWgslShaderCompiler(),
            new ShaderVariantArchiveMetadata(
                "Shaders.aiboushaders",
                new Dictionary<string, string>(StringComparer.Ordinal),
                [new ShaderVariantCapabilityTier("webgpu", false, false, false)]));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            archive.VerifyRuntimeConfiguration(
                new Dictionary<string, string>(StringComparer.Ordinal),
                new ShaderVariantCapabilityTier("mesh", true, false, false)));

        Assert.Contains("runtime tier 'mesh'", error.Message);
        Assert.Contains(@"Content\Shaders.aiboushaders", error.Message);
    }

    [Fact]
    public void FindMissingVariants_IsSortedDistinctAndIndependentOfInputOrder()
    {
        IReadOnlyList<string> missing = ShaderVariantCoverage.FindMissingVariants(
            ["zeta", "alpha", "zeta", "present"],
            ["present"]);

        Assert.Equal(["alpha", "zeta"], missing);
    }

    [Fact]
    public void VerifyCoverage_ReportsEveryMissingCaptureIdentityInSortedActionableError()
    {
        var compiler = new PrecompiledWgslShaderCompiler();
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("wgsl", compiler);
        capture.Compile(new ShaderCompileRequest("present", "@vertex fn Main() {}", "Main", ShaderStage.Vertex));
        capture.Compile(new ShaderCompileRequest("zeta", "@vertex fn Zeta() {}", "Zeta", ShaderStage.Vertex));
        capture.Compile(new ShaderCompileRequest("alpha", "@vertex fn Alpha() {}", "Alpha", ShaderStage.Vertex));

        ShaderVariantArchive cookedCapture = ShaderVariantArchive.Capture("wgsl", compiler);
        cookedCapture.Compile(new ShaderCompileRequest("present", "@vertex fn Main() {}", "Main", ShaderStage.Vertex));
        ShaderVariantArchive cooked = ShaderVariantArchive.Open("wgsl", cookedCapture.ToArray());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => ShaderVariantCoverage.VerifyCoverage(capture, cooked));
        int alpha = error.Message.IndexOf("source:alpha:", StringComparison.Ordinal);
        int zeta = error.Message.IndexOf("source:zeta:", StringComparison.Ordinal);
        Assert.True(alpha >= 0 && zeta > alpha, error.Message);
        Assert.Contains("ShaderSet", error.Message, StringComparison.Ordinal);
    }
}
