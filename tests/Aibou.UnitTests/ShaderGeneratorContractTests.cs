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
