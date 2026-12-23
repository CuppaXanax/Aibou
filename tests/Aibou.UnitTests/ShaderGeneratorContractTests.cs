using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderGeneratorContractTests
{
    [Fact]
    public void SingleGraphicsPair_EmitsTypedPassAndStageSignatures()
    {
        const string source = """
            [AibouShader("Pair", LogicalPath = "Tests/Pair")]
            internal static partial class PairShader
            {
                [ConstantBuffer]
                [ShaderBinding(0, 0)]
                private static Constants Cb;

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS(VSIn input) => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(VSOut input) => Cb.Color;

                internal struct VSIn
                {
                    [VertexInput("POSITION")]
                    public Float3 Position;
                }

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }

                internal struct Constants
                {
                    public Float4 Color;
                }
            }
            """;
        GeneratorRun run = Run(source);
        run.AssertNoErrors();
        string generated = run.Source("PairShader");
        Assert.Contains("public static class Entries", generated);
        Assert.Contains("public static class Programs", generated);
        Assert.Contains("ShaderProgramReference Pass => Programs.Pass", generated);

        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(ShaderContractKind.Program, contract.Kind);
        Assert.Equal(2, contract.Entries.Count);
        Assert.Single(contract.Programs);
        Assert.Contains(contract.Entries.Single(entry => entry.Name == "MainVS").Signature.Outputs, field => field.Semantic == "SV_POSITION");
        Assert.Contains(contract.Entries.Single(entry => entry.Name == "MainPS").Signature.Inputs, field => field.Semantic == "TEXCOORD0");
        ShaderResourceDescriptor resource = Assert.Single(contract.Resources);
        Assert.Equal(ShaderResourceKind.ConstantBuffer, resource.Kind);
        Assert.Single(contract.Entries.Single(entry => entry.Name == "MainPS").ResourceIds);

        GeneratorRun renamed = Run(source.Replace("PairShader", "RenamedShader", StringComparison.Ordinal));
        renamed.AssertNoErrors();
        ShaderContract after = ShaderContractCodec.Deserialize(renamed.Constant("__AibouShaderManifest"));
        Assert.Equal(contract.AssetId, after.AssetId);
        Assert.Equal(contract.Programs[0].AssetId, after.Programs[0].AssetId);
        Assert.Equal(resource.AssetId, after.Resources[0].AssetId);
    }

    [Fact]
    public void ExplicitMultiEntryPrograms_EmitNamedProgramAndSurfaceReferencesWithoutPass()
    {
        GeneratorRun run = Run("""
            [AibouShader("Lighting", LogicalPath = "Tests/Lighting")]
            [ShaderProgram("Sky", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(SkyPS))]
            [ShaderProgram("Clouds", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(CloudPS))]
            [ShaderSurface("Atmosphere", "Sky", "Clouds")]
            internal static partial class LightingShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut FullscreenVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 SkyPS(VSOut input) => input.Color;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 CloudPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            internal static class Consumer
            {
                internal static ShaderProgramReference Sky => LightingShader.Programs.Sky;
                internal static ShaderProgramReference Clouds => LightingShader.Programs.Clouds;
                internal static ShaderSurfaceReference Surface => LightingShader.Surface;
            }
            """);

        run.AssertNoErrors();
        Assert.DoesNotContain("ShaderProgramReference Pass =>", run.Source("LightingShader"));

        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(2, contract.Programs.Count);
        Assert.Single(contract.Surfaces);
        Assert.Equal(2, contract.Surfaces[0].ProgramIds.Count);
    }

    [Fact]
    public void MixedComputeAndGraphicsEntries_InferProgramsWithoutAmbiguity()
    {
        GeneratorRun run = Run("""
            [AibouShader("Mixed")]
            internal static partial class MixedShader
            {
                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(1, 1, 1)]
                public static void BuildCS() { }

                [ShaderEntry(ShaderStageKind.Compute)]
                [NumThreads(1, 1, 1)]
                public static void CullCS() { }

                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        Assert.Equal(3, contract.Programs.Count);
        Assert.Contains(contract.Programs, program => program.Name == "BuildCS");
        Assert.Contains(contract.Programs, program => program.Name == "CullCS");
        Assert.Contains(contract.Programs, program => program.Name == "Pass");
    }

    [Fact]
    public void PortableAndWaveEntries_EmitIsolatedArtifactsWithPrecomputedFingerprints()
    {
        GeneratorRun run = Run("""
            [AibouShader("Tiered", LogicalPath = "Tests/Tiered")]
            internal static partial class TieredShader
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderContractEntry portable = contract.Entries.Single(entry => entry.Name == "PortableCS");
        ShaderContractEntry wave = contract.Entries.Single(entry => entry.Name == "WaveCS");
        Assert.Equal(0u, portable.RequiredFeatures);
        Assert.Equal((uint)ShaderFeature.WaveOperations, wave.RequiredFeatures);

        string generated = run.Source("TieredShader");
        Assert.Contains("Hlsl/Tests/Tiered/entries/" + portable.AssetId + ".hlsl", generated);
        Assert.Contains("Hlsl/Tests/Tiered/entries/" + wave.AssetId + ".hlsl", generated);
        Assert.Contains("Wgsl/Tests/Tiered/entries/" + portable.AssetId + ".wgsl", generated);
        Assert.DoesNotContain("Wgsl/Tests/Tiered/entries/" + wave.AssetId + ".wgsl", generated);
        Assert.Contains("sha256:", generated);
        Assert.Contains("entryIds: new string[] { \"" + portable.AssetId + "\" }", generated);
    }

    [Fact]
    public void ExplicitFallbackChains_AreStoredByStableEntryIdentity()
    {
        GeneratorRun run = Run("""
            [AibouShader("Tiered")]
            internal static partial class TieredShader
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(PortableCS)), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """);

        run.AssertNoErrors();
        ShaderContract contract = ShaderContractCodec.Deserialize(run.Constant("__AibouShaderManifest"));
        ShaderContractEntry portable = contract.Entries.Single(entry => entry.Name == "PortableCS");
        ShaderContractEntry wave = contract.Entries.Single(entry => entry.Name == "WaveCS");
        Assert.Equal(portable.AssetId, wave.FallbackEntryId);
        Assert.DoesNotContain("WaveActiveCountBits", run.Constant($"__AibouShaderEntryHlsl_{Guid.Parse(portable.AssetId):N}"));
        Assert.Contains("WaveActiveCountBits", run.Constant($"__AibouShaderEntryHlsl_{Guid.Parse(wave.AssetId):N}"));
    }

    [Fact]
    public void MissingFallbackEntry_ReportsDiagnostic()
    {
        Run("""
            [AibouShader("MissingFallback")]
            internal static partial class MissingFallbackShader
            {
                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = "MissingCS"), NumThreads(1)]
                public static void MainCS() { }
            }
            """).AssertDiagnostic("AIBOU095");
    }

    [Fact]
    public void CyclicOrMoreRestrictiveFallback_ReportsDiagnostic()
    {
        Run("""
            [AibouShader("InvalidFallback")]
            internal static partial class InvalidFallbackShader
            {
                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(WaveCS)), NumThreads(1)]
                public static void PortableCS() { }

                [ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(PortableCS)), NumThreads(1)]
                public static void WaveCS()
                {
                    uint count = ShaderMath.WaveActiveCountBits(true);
                }
            }
            """).AssertDiagnostic("AIBOU095");
    }

    [Fact]
    public void EntryArtifactSelection_UsesExplicitFallbackAtCapabilityAndLanguageBoundaries()
    {
        const string contractId = "d1000000-0000-0000-0000-000000000001";
        const string portableId = "d1000000-0000-0000-0000-000000000002";
        const string waveId = "d1000000-0000-0000-0000-000000000003";
        var portable = new ShaderContractEntry(
            portableId,
            "Portable",
            ShaderContractStage.Compute,
            new ShaderStageSignature(),
            threadGroupSizeX: 1,
            threadGroupSizeY: 1,
            threadGroupSizeZ: 1);
        var wave = new ShaderContractEntry(
            waveId,
            "Wave",
            ShaderContractStage.Compute,
            new ShaderStageSignature(),
            requiredFeatures: (uint)ShaderFeature.WaveOperations,
            threadGroupSizeX: 1,
            threadGroupSizeY: 1,
            threadGroupSizeZ: 1,
            fallbackEntryId: portableId);
        var contract = new ShaderContract(
            contractId,
            "Tiered",
            ShaderContractKind.Program,
            entries: new[] { portable, wave });
        var module = new GeneratedShaderModule(
            "Tiered",
            new[]
            {
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "aggregate", "all.hlsl", entryIds: new[] { portableId, waveId }),
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "portable", "portable.hlsl", fingerprint: "sha256:" + new string('a', 64), entryIds: new[] { portableId }),
                new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "wave", "wave.hlsl", fingerprint: "sha256:" + new string('b', 64), entryIds: new[] { waveId }),
                new GeneratedShaderArtifact(ShaderLanguage.Wgsl, "portable-wgsl", "portable.wgsl", entryIds: new[] { portableId }),
            },
            new[]
            {
                new GeneratedShaderEntry("Portable", ShaderStageKind.Compute, 1, 1, 1, AssetId: portableId),
                new GeneratedShaderEntry("Wave", ShaderStageKind.Compute, 1, 1, 1, ShaderFeature.WaveOperations, waveId, portableId),
            },
            ShaderFeature.None,
            contract);
        var reference = new ShaderEntryReference(Guid.Parse(contractId), Guid.Parse(waveId), ShaderStageKind.Compute);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Hlsl, reference, ShaderFeature.None, out GeneratedShaderEntry? lowTier, out GeneratedShaderArtifact? lowArtifact));
        Assert.Equal("Portable", lowTier.Name);
        Assert.Equal("portable.hlsl", lowArtifact.LogicalPath);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Hlsl, reference, ShaderFeature.WaveOperations, out GeneratedShaderEntry? highTier, out GeneratedShaderArtifact? highArtifact));
        Assert.Equal("Wave", highTier.Name);
        Assert.Equal("wave.hlsl", highArtifact.LogicalPath);

        Assert.True(module.TrySelectArtifact(ShaderLanguage.Wgsl, reference, ShaderFeature.WaveOperations, out GeneratedShaderEntry? wgslEntry, out GeneratedShaderArtifact? wgslArtifact));
        Assert.Equal("Portable", wgslEntry.Name);
        Assert.Equal("portable.wgsl", wgslArtifact.LogicalPath);
        Assert.True(module.TrySelectArtifact(ShaderLanguage.Wgsl, reference, ShaderFeature.None, out GeneratedShaderEntry? lowTierWgslEntry, out _));
        Assert.Equal("Portable", lowTierWgslEntry.Name);
        Assert.False(module.TrySelectArtifact(
            ShaderLanguage.Hlsl,
            new ShaderEntryReference(Guid.Parse(contractId), Guid.Parse(waveId), ShaderStageKind.Pixel),
            ShaderFeature.WaveOperations,
            out _,
            out _));

        var aggregateOnlyModule = new GeneratedShaderModule(
            "Tiered",
            new[] { new GeneratedShaderArtifact(ShaderLanguage.Hlsl, "aggregate", "all.hlsl", entryIds: new[] { portableId, waveId }) },
            module.Entries,
            ShaderFeature.None,
            contract);
        Assert.False(aggregateOnlyModule.TrySelectArtifact(
            ShaderLanguage.Hlsl,
            reference,
            ShaderFeature.WaveOperations,
            out _,
            out _));
    }

    [Fact]
    public void ComputeEntryCannotBeUsedAsAGraphicsProgram()
    {
        Run("""
            [AibouShader("WrongStage")]
            [ShaderProgram("Draw", ShaderProgramKind.Graphics, nameof(Simulate))]
            internal static partial class Simulation
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void Simulate() { }
            }
            """).AssertDiagnostic("AIBOU092");
    }

    [Fact]
    public void DuplicateExplicitAssetIdsFailEvenWhenNamesDiffer()
    {
        Run("""
            [AibouShader("One"), ShaderAssetId("83479eaa-b4a0-480f-9e4b-18845977fe48")]
            internal static partial class First
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void FirstCS() { }
            }
            [AibouShader("Two"), ShaderAssetId("83479eaa-b4a0-480f-9e4b-18845977fe48")]
            internal static partial class Second
            {
                [ShaderEntry(ShaderStageKind.Compute), NumThreads(1)]
                public static void SecondCS() { }
            }
            """).AssertDiagnostic("AIBOU091");
    }

    [Fact]
    public void MultiplePossibleGraphicsPairs_ReportAmbiguousComposition()
    {
        GeneratorRun run = Run("""
            [AibouShader("Ambiguous")]
            internal static partial class AmbiguousShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 FirstPS(VSOut input) => input.Color;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 SecondPS(VSOut input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertDiagnostic("AIBOU093");
    }

    [Fact]
    public void MismatchedStageOutputType_ReportsInterfaceDiagnostic()
    {
        GeneratorRun run = Run("""
            [AibouShader("BadInterface")]
            internal static partial class BadInterfaceShader
            {
                [ShaderEntry(ShaderStageKind.Vertex)]
                public static VSOut MainVS() => default;

                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS(PSIn input) => input.Color;

                internal struct VSOut
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float3 Color;
                }

                internal struct PSIn
                {
                    [SvPosition]
                    public Float4 Position;
                    public Float4 Color;
                }
            }
            """);

        run.AssertDiagnostic("AIBOU094");
    }

    [Fact]
    public void TemplateAndSourceModule_EmitSeparateContractKindsAndDependencies()
    {
        GeneratorRun run = Run("""
            [ShaderModule("Tests/Helpers")]
            internal static partial class HelpersModule
            {
                public static float Value() => 1.0f;
            }

            [ShaderModule]
            internal static partial class InlineLibrary
            {
                public static float Add(float left, float right) => left + right;
            }

            [AibouShader("Template", LogicalPath = "Tests/Template", Template = true)]
            [ShaderInclude("AibouSurface", IsSystem = true)]
            internal static partial class TemplateShader
            {
                [ShaderEntry(ShaderStageKind.Pixel)]
                [return: SvTarget]
                public static Float4 MainPS() => new Float4(HelpersModule.Value());
            }
            """);

        run.AssertNoErrors();
        ShaderContract template = ShaderContractCodec.Deserialize(run.ConstantFor("TemplateShader", "__AibouShaderManifest"));
        ShaderContract include = ShaderContractCodec.Deserialize(run.ConstantFor("HelpersModule", "__AibouShaderManifest"));
        ShaderContract library = ShaderContractCodec.Deserialize(run.ConstantFor("InlineLibrary", "__AibouShaderManifest"));
        Assert.Equal(ShaderContractKind.Template, template.Kind);
        Assert.Equal(ShaderContractKind.Include, include.Kind);
        Assert.Equal(ShaderContractKind.Library, library.Kind);
        Assert.Contains(template.Dependencies, dependency => dependency.Kind == ShaderDependencyKind.Module && dependency.AssetId == include.AssetId);
        Assert.Contains(template.Dependencies, dependency => dependency.Kind == ShaderDependencyKind.SystemInclude && dependency.IsSystem);
    }

    private static GeneratorRun Run(string source)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree tree = CSharpSyntaxTree.ParseText("using Aibou.Shaders;\nusing Aibou.Shaders.Contracts;\nnamespace ContractTests;\n" + source, parseOptions);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
                           Path.GetFileName(path) is "netstandard.dll" or "mscorlib.dll")
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, typeof(Float4).Assembly.GetName().Name + ".dll")))
            .ToArray();
        CSharpCompilation compilation = CSharpCompilation.Create(
            "ShaderGeneratorContractTestAssembly",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ShaderGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out ImmutableArray<Diagnostic> diagnostics);
        return new GeneratorRun(output, diagnostics, driver.GetRunResult().Results.Single().GeneratedSources);
    }

    private sealed record GeneratorRun(
        Compilation Output,
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<GeneratedSourceResult> GeneratedSources)
    {
        public void AssertNoErrors()
        {
            Diagnostic[] errors = Output.GetDiagnostics()
                .Concat(Diagnostics)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Distinct()
                .ToArray();
            Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        }

        public void AssertDiagnostic(string id) =>
            Assert.Contains(Diagnostics, diagnostic => diagnostic.Id == id && diagnostic.Severity == DiagnosticSeverity.Error);

        public string Source(string typeName) =>
            GeneratedSources.Single(result => result.HintName.Contains("." + typeName + ".", StringComparison.Ordinal)).SourceText.ToString();

        public string Constant(string name) => ConstantFor(null, name);

        public string ConstantFor(string? typeName, string name)
        {
            foreach (SyntaxTree tree in Output.SyntaxTrees)
            {
                if (!tree.FilePath.Contains("Aibou.Shaders.Generator", StringComparison.Ordinal) ||
                    tree.FilePath.Contains("Registry", StringComparison.Ordinal) ||
                    (typeName is not null && !tree.FilePath.Contains("." + typeName + ".", StringComparison.Ordinal)))
                {
                    continue;
                }

                SemanticModel model = Output.GetSemanticModel(tree);
                foreach (VariableDeclaratorSyntax declarator in tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>())
                {
                    if (declarator.Identifier.Text == name &&
                        model.GetDeclaredSymbol(declarator) is IFieldSymbol { IsConst: true, ConstantValue: string value })
                    {
                        return value;
                    }
                }
            }

            throw new InvalidOperationException($"Generated constant '{name}' was not found.");
        }
    }
}
