using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderVariantCoverageTests
{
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
