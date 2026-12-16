using System.Collections.Immutable;
using System.IO;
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
        Assert.DoesNotContain("System.Reflection", source);
        Assert.True(source.IndexOf("\"display_name\"", StringComparison.Ordinal) <
                    source.IndexOf("\"Health\"", StringComparison.Ordinal));
        Assert.Contains("true),", source);

        GeneratorRun codecRun = Run("""
            using Aibou.ComponentModel;
            namespace Example;
            [Component(GenerateCodec = true, GenerateEditorBindings = true)]
            public struct Position
            {
                public int X;
                public string Name { get; set; }
            }
            """);
        Assert.Empty(codecRun.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        string generated = codecRun.GeneratedSources.Single().SourceText.ToString();
        Assert.Contains("IComponentCodec<global::Example.Position>", generated);
        Assert.Contains("ComponentFieldBinding<global::Example.Position>", generated);
        Assert.Contains("writer.Write(value.X)", generated);
    }

    [Fact]
    public void CodecAndEditorBindings_RoundTripAndUpdateWithoutReflection()
    {
        Assert.True(GeneratedComponentMetadataRegistry.TryGet<GeneratedCodecProbe>(out var descriptor));
        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.Codec);

        GeneratedCodecProbe value = descriptor.Factory();
        descriptor.Fields.Span[0].Setter(ref value, 42);
        descriptor.Fields.Span[1].Setter(ref value, "updated");
        Assert.Equal(42, descriptor.Fields.Span[0].Getter(in value));
        Assert.Equal("updated", descriptor.Fields.Span[1].Getter(in value));

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            descriptor.Codec.Write(writer, in value);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        GeneratedCodecProbe decoded = descriptor.Codec.Read(reader);
        Assert.Equal(42, decoded.Count);
        Assert.Equal("updated", decoded.Label);
        Assert.Equal(0, decoded.TransientState);

        using var incompatible = new MemoryStream();
        using (var writer = new BinaryWriter(incompatible, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(1);
            writer.Write(2);
        }

        incompatible.Position = 0;
        using var incompatibleReader = new BinaryReader(incompatible);
        Assert.Throws<InvalidDataException>(() => descriptor.Codec.Read(incompatibleReader));
    }

    [Fact]
    public void UnsupportedCodecMember_ProducesGeneratorDiagnostic()
    {
        GeneratorRun run = Run("""
            using Aibou.ComponentModel;
            namespace Example;
            [Component(GenerateCodec = true)]
            public struct Unsupported
            {
                public System.DateTime Timestamp { get; set; }
            }
            """);

        Assert.Contains(run.Diagnostics, static diagnostic =>
            diagnostic.Id == "AIBOUCOMP001" && diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Component(Name = "GeneratedCodecProbe", Version = 2, GenerateCodec = true, GenerateEditorBindings = true)]
    public struct GeneratedCodecProbe
    {
        public int Count;
        public string Label { get; set; }
        [ComponentField(Transient = true)]
        public int TransientState;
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
        ComponentMetadata metadata = GeneratedComponentMetadataRegistry.Components.Span
            .ToArray()
            .Single(static component => component.Name == "RuntimeProbe");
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
            .Append(MetadataReference.CreateFromFile(typeof(ComponentAttribute).Assembly.Location))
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
