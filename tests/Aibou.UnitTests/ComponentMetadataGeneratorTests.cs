using System.Collections.Immutable;
using System.Linq;
using Aibou.ComponentModel;
using Aibou.ComponentModel.Generated;
using Aibou.Components.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ComponentMetadataGeneratorTests
{
    [Fact]
    public void OptInComponent_ProducesStableReflectionFreeMetadata()
    {
        GeneratorRun run = Run("""
            using Aibou.ComponentModel;

            namespace Example;

            [Component(Name = "Player", Version = 3)]
            public partial struct PlayerComponent
            {
                [ComponentField(Order = 1)]
                public int Health;

                [ComponentField(Order = 0, Name = "display_name")]
                public string Name { get; set; }

                [ComponentField(Transient = true)]
                public float DebugValue;
            }
            """);

        Assert.Empty(run.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        string source = run.GeneratedSources.Single().SourceText.ToString();
        Assert.Contains("global::Example.PlayerComponent", source);
        Assert.Contains("\"display_name\"", source);
        Assert.DoesNotContain("\"Name\"", source);
        Assert.Contains("\"DebugValue\"", source);
        Assert.True(source.IndexOf("\"display_name\"", StringComparison.Ordinal) <
                    source.IndexOf("\"Health\"", StringComparison.Ordinal));
        Assert.Contains("true),", source);
    }

    [Fact]
    public void UnannotatedComponent_IsNotGenerated()
    {
        GeneratorRun run = Run("""
            namespace Example;
            public struct NotAComponent { public int Value; }
            """);

        Assert.DoesNotContain(
            run.GeneratedSources,
            static source => source.SourceText.ToString().Contains("NotAComponent", StringComparison.Ordinal));
    }

    [Component(Name = "RuntimeProbe")]
    private struct RuntimeProbe
    {
        public int Value { get; set; }
    }

    [Fact]
    public void GeneratedRuntimeRegistry_IsAotFriendlyAndReadable()
    {
        ComponentMetadata metadata = GeneratedComponentMetadataRegistry.Components.Span[0];
        Assert.Equal("RuntimeProbe", metadata.Name);
        Assert.Equal(1, metadata.Fields.Length);
        Assert.Equal("Value", metadata.Fields.Span[0].Name);
    }

    private static GeneratorRun Run(string source)
    {
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, parseOptions);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(static path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(Path.Combine(AppContext.BaseDirectory, "Aibou.Abstractions.dll")))
            .ToArray();
        CSharpCompilation compilation = CSharpCompilation.Create(
            "ComponentGeneratorTestAssembly",
            [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ComponentMetadataGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out ImmutableArray<Diagnostic> diagnostics);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        return new GeneratorRun(diagnostics, driver.GetRunResult().Results.Single().GeneratedSources);
    }

    private sealed record GeneratorRun(
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<GeneratedSourceResult> GeneratedSources);
}
