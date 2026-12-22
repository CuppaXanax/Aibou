using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Shaders.Cooker;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderVariantCoverageTests
{
    [Fact]
    public void Bundle_SelectsOnlyTheRequestedBackendAndPreservesSingleArchiveBytes()
    {
        var request = new ShaderCompileRequest("Game", "source", "Main", ShaderStage.Vertex);
        byte[] Capture(string format, byte marker)
        {
            var capture = ShaderVariantArchive.Capture(format, new MarkerCompiler(marker));
            capture.Compile(request);
            return capture.ToArray();
        }

        byte[] dxil = Capture("dxil", 1);
        byte[] spirv = Capture("spirv", 2);
        var inputs = new Dictionary<string, byte[]> { ["spirv"] = spirv, ["dxil"] = dxil };
        byte[] bundle = ShaderVariantArchive.Bundle(inputs);
        Assert.Equal(bundle, ShaderVariantArchive.Bundle(new Dictionary<string, byte[]> { ["dxil"] = dxil, ["spirv"] = spirv }));
        Assert.Equal(dxil, ShaderVariantArchive.Bundle(new Dictionary<string, byte[]> { ["dxil"] = dxil }));
        Assert.Equal(new byte[] { 1 }, ShaderVariantArchive.Open("dxil", bundle).Compile(request).Bytecode);
        Assert.Equal(new byte[] { 2 }, ShaderVariantArchive.Open("spirv", bundle).Compile(request).Bytecode);
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Open("wgsl", bundle));
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Bundle(new Dictionary<string, byte[]> { ["spirv"] = dxil }));
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Bundle(new Dictionary<string, byte[]> { ["dxil"] = bundle }));
        bundle[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => ShaderVariantArchive.Open("dxil", bundle));
    }

    private sealed class MarkerCompiler(byte marker) : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) => new([marker], request.Name, FromCache: false);
    }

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
    public void GeneratedEntry_ReplaysByCompileInputsRegardlessOfDiagnosticName()
    {
        var compiler = new PrecompiledWgslShaderCompiler();
        ShaderVariantArchive cook = ShaderVariantArchive.Capture("wgsl", compiler);
        var request = new ShaderCompileRequest("Module", "@vertex fn Main() {}", "Main", ShaderStage.Vertex);
        cook.Compile(request);
        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", cook.ToArray());
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("wgsl", compiler);
        var labeled = request with { Name = "Custom:MainVS" };
        capture.Compile(labeled);
        ShaderVariantCoverage.VerifyCoverage(capture, packaged);
        Assert.Same(packaged.Compile(request).Bytecode, packaged.Compile(labeled).Bytecode);
        Assert.Throws<InvalidOperationException>(() => packaged.Compile(labeled with
        {
            Defines = new Dictionary<string, string> { ["MODE"] = "other" }
        }));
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
