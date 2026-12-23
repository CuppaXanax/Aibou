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
    public void ProgramKeyedArchive_ResolvesBeforePreparingSourceAndIgnoresDiagnosticInputs()
    {
        ShaderProgramKey programKey = CreateProgramKey();
        Assert.Equal(programKey, CreateProgramKey());
        Assert.Equal(
            new ShaderCompileRequest("same", "source", "Main", ShaderStage.Vertex, ProgramKey: programKey),
            new ShaderCompileRequest("same", "source", "Main", ShaderStage.Vertex, ProgramKey: CreateProgramKey()));
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("wgsl", new MarkerCompiler(42));
        var original = new ShaderCompileRequest(
            "cook-label",
            "cook source",
            "Main",
            ShaderStage.Vertex,
            TargetProfile: programKey.TargetProfile,
            ProgramKey: programKey);
        capture.Compile(original);
        byte[] beforeRename = capture.ToArray();
        Assert.True(capture.Compile(original with { Name = "renamed" }).FromCache);
        Assert.Equal(beforeRename, capture.ToArray());

        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", capture.ToArray());
        bool prepared = false;
        ShaderCompileResult result = packaged.Resolve(programKey, ShaderStage.Vertex, "Main", null, () =>
        {
            prepared = true;
            throw new InvalidOperationException("Packaged resolution must not prepare shader source.");
        });

        Assert.False(prepared);
        Assert.Equal(new byte[] { 42 }, result.Bytecode);
        Assert.True(result.FromCache);
        Assert.StartsWith("program:v1:", Assert.Single(packaged.VariantIdentities), StringComparison.Ordinal);

        ShaderCompileResult renamed = packaged.Compile(new ShaderCompileRequest(
            "runtime-label",
            "different runtime source",
            "Main",
            ShaderStage.Vertex,
            TargetProfile: programKey.TargetProfile,
            ProgramKey: programKey));
        Assert.Equal(new byte[] { 42 }, renamed.Bytecode);
        Assert.True(renamed.FromCache);
    }

    [Fact]
    public void ProgramKeyedArchive_InvalidatesEverySemanticContractDimension()
    {
        ShaderProgramKey key = CreateProgramKey();
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("wgsl", new MarkerCompiler(42));
        capture.Compile(new ShaderCompileRequest(
            "cook",
            "source",
            "Main",
            ShaderStage.Vertex,
            TargetProfile: key.TargetProfile,
            ProgramKey: key));
        ShaderVariantArchive packaged = ShaderVariantArchive.Open("wgsl", capture.ToArray());

        ShaderProgramKey[] staleKeys =
        [
            CreateProgramKey(programIdentity: "other-program"),
            CreateProgramKey(normalizedChoices: "quality=high"),
            CreateProgramKey(targetProfile: "6_6"),
            CreateProgramKey(layoutFingerprint: "layout-v2"),
            CreateProgramKey(schemaVersion: 2),
            CreateProgramKey(dependencyFingerprint: "dependencies-v2")
        ];
        foreach (ShaderProgramKey staleKey in staleKeys)
        {
            Assert.NotEqual(key.Identity, staleKey.Identity);
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                packaged.Compile(new ShaderCompileRequest(
                    "runtime",
                    "same source",
                    "Main",
                    ShaderStage.Vertex,
                    TargetProfile: staleKey.TargetProfile,
                    ProgramKey: staleKey)));
            Assert.Contains("coverage failed", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Throws<ArgumentException>(() => packaged.Compile(new ShaderCompileRequest(
            "runtime",
            "same source",
            "Main",
            ShaderStage.Vertex,
            TargetProfile: key.TargetProfile,
            ProgramKey: CreateProgramKey(target: "dxil"))));
    }

    [Fact]
    public void ProgramKeyedArchive_BindsGenericHlslAndIncludesSortedRequestDefines()
    {
        ShaderProgramKey genericKey = CreateProgramKey(target: "hlsl");
        IReadOnlyDictionary<string, string> unsortedDefines = new Dictionary<string, string>
        {
            ["Z"] = "last",
            ["A"] = "first"
        };
        ShaderVariantArchive dxilCapture = ShaderVariantArchive.Capture("dxil", new MarkerCompiler(1));
        dxilCapture.Compile(new ShaderCompileRequest(
            "cook",
            "source",
            "Main",
            ShaderStage.Vertex,
            unsortedDefines,
            genericKey.TargetProfile,
            genericKey));
        ShaderVariantArchive dxil = ShaderVariantArchive.Open("dxil", dxilCapture.ToArray());

        ShaderCompileRequest request = new(
            "runtime",
            "different source",
            "Main",
            ShaderStage.Vertex,
            new Dictionary<string, string>
            {
                ["A"] = "first",
                ["Z"] = "last"
            },
            genericKey.TargetProfile,
            genericKey);
        Assert.Equal(new byte[] { 1 }, dxil.Compile(request).Bytecode);
        Assert.Equal(new byte[] { 1 }, dxil.Compile(request with
        {
            Defines = new Dictionary<string, string>
            {
                ["Z"] = "last",
                ["A"] = "first"
            }
        }).Bytecode);
        Assert.Throws<InvalidOperationException>(() => dxil.Compile(request with
        {
            Defines = new Dictionary<string, string> { ["A"] = "different" }
        }));

        ShaderVariantArchive spirvCapture = ShaderVariantArchive.Capture("spirv", new MarkerCompiler(2));
        spirvCapture.Compile(request);
        Assert.NotEqual(dxil.VariantIdentities[0], spirvCapture.VariantIdentities[0]);
        Assert.Equal(new byte[] { 2 }, ShaderVariantArchive.Open("spirv", spirvCapture.ToArray()).Compile(request).Bytecode);
    }

    [Fact]
    public void ProgramKeyedCoverage_RequiresTheSameVersionedIdentity()
    {
        ShaderProgramKey key = CreateProgramKey();
        ShaderProgramKey stale = CreateProgramKey(layoutFingerprint: "layout-v2");

        Assert.Empty(ShaderVariantCoverage.FindMissingVariants([key.Identity], [key.Identity]));
        Assert.Equal([key.Identity], ShaderVariantCoverage.FindMissingVariants([key.Identity], [stale.Identity]));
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

    private static ShaderProgramKey CreateProgramKey(
        string programIdentity = "asset:paint/pass:forward",
        string normalizedChoices = "quality=default",
        string target = "wgsl",
        string targetProfile = "6_0",
        string layoutFingerprint = "layout-v1",
        int schemaVersion = 1,
        string dependencyFingerprint = "dependencies-v1") =>
        new(
            programIdentity,
            normalizedChoices,
            target,
            targetProfile,
            layoutFingerprint,
            schemaVersion,
            dependencyFingerprint);
}
