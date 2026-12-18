using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Aibou.ComponentModel;
using Aibou.ComponentModel.Generated;
using Aibou.Components.Generator;
using Aibou.Content.Cooking;
using Aibou.Content.Serialization;
using Aibou.Networking;
using Aibou.World.Networking;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ComponentMetadataGeneratorTests
{
    [Fact]
    public void DependencyOrder_PrefersEarliestReadySystemAndRejectsCycles()
    {
        string[] systems = ["input", "movement", "audio"];
        SystemDependencyMetadata movement = new("movement", "input", before: false);
        Assert.Equal(systems, SystemDependencyOrder.Order(systems, [movement, movement]));
        Assert.Throws<InvalidOperationException>(() =>
            SystemDependencyOrder.Order(systems, [movement, new("input", "movement", before: false)]));
    }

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

        using var assetStream = new MemoryStream();
        AibouBinaryCodec.WriteComponent(assetStream, descriptor.Codec, in value);
        assetStream.Position = 0;
        GeneratedCodecProbe assetValue = AibouBinaryCodec.ReadComponent(assetStream, descriptor.Codec);
        Assert.Equal(value.Count, assetValue.Count);
        Assert.Equal(value.Label, assetValue.Label);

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

    [Fact]
    public void NetworkCodecGeneration_IsOptIn()
    {
        GeneratorRun run = Run("""
            using Aibou.ComponentModel;
            namespace Example;
            [Component]
            public struct LocalOnly { public int Value; }
            """);

        string generated = run.GeneratedSources.Single().SourceText.ToString();
        Assert.DoesNotContain("INetComponentSerializer", generated);
        Assert.DoesNotContain("TryGetNetworkSerializer", generated);
    }

    [Fact]
    public void InvalidComponentShapesAndDuplicateNames_ProduceDiagnosticsWithoutBrokenOutput()
    {
        GeneratorRun run = Run("""
            using Aibou.ComponentModel;
            namespace Example;
            public static class Outer<T>
            {
                [Component(GenerateCodec = true)]
                public struct Nested { public int Value; }
            }
            [Component(GenerateCodec = true)]
            public class RequiredProbe { public required int Value { get; set; } }
            [Component(GenerateCodec = true)]
            public struct InitOnlyProbe { public int Value { get; init; } }
            [Component(Name = "duplicate")]
            public struct First { [ComponentField(Name = "same")] public int A; [ComponentField(Name = "same")] public int B; }
            [Component(Name = "duplicate")]
            public struct Second { public int Value; }
            """);

        Assert.Contains(run.Diagnostics, static diagnostic => diagnostic.Id == "AIBOUCOMP001");
        Assert.Contains(run.Diagnostics, static diagnostic => diagnostic.Id == "AIBOUCOMP003");
        Assert.Contains(run.Diagnostics, static diagnostic => diagnostic.Id == "AIBOUCOMP004");
        string generated = run.GeneratedSources.Single().SourceText.ToString();
        Assert.DoesNotContain("ComponentMetadataDescriptor<global::Example.RequiredProbe>", generated);
        Assert.DoesNotContain("ComponentMetadataDescriptor<global::Example.Outer<T>.Nested>", generated);
    }

    [Fact]
    public void FeatureRegistry_GeneratesUsableDependenciesBindingsCommandsAndAssetReferences()
    {
        var target = new GeneratedFeatureBindingTarget();
        GeneratedMaterialBinding material = GeneratedComponentFeatureRegistry.MaterialBindings.ToArray()
            .Single(static binding => binding.ParameterName == "roughness");
        material.Setter(target, 0.75f);
        Assert.Equal(0.75f, material.Getter(target));

        GeneratedConfigurationBinding configuration = GeneratedComponentFeatureRegistry.ConfigurationBindings.ToArray()
            .Single(static binding => binding.Key == "render.max");
        configuration.Apply(target, "37");
        Assert.Equal(37, target.Maximum);

        Assert.True(GeneratedComponentFeatureRegistry.TryGetConsoleCommand("feature-set", out var command));
        Assert.NotNull(command);
        command.Invoke(["12", "active"]);
        Assert.Equal(12, GeneratedFeatureCommands.LastValue);
        Assert.Equal("active", GeneratedFeatureCommands.LastName);
        Assert.Throws<ArgumentException>(() => command.Invoke(["12"]));

        string expectedSystemName = "global::" + typeof(GeneratedFeatureSystem).FullName!.Replace('+', '.');
        SystemDependencyMetadata dependency = GeneratedComponentFeatureRegistry.SystemDependencies.ToArray()
            .Single(item => item.SystemTypeName == expectedSystemName);
        string[] ordered = SystemDependencyOrder.Order(
            [dependency.SystemTypeName, dependency.DependencyTypeName],
            GeneratedComponentFeatureRegistry.SystemDependencies.Span);
        Assert.Equal(dependency.DependencyTypeName, ordered[0]);
        Assert.Single(GeneratedComponentFeatureRegistry.AssetReferences.Span.ToArray(),
            static reference => reference.Path == "assets/generated-feature.asset");
    }

    [Fact]
    public void FeatureGenerator_ReportsUnsupportedAndDuplicateDeclarations()
    {
        GeneratorRun run = RunFeatures("""
            using Aibou.ComponentModel;
            namespace Example;
            public class Generic<T>
            {
                [MaterialBinding("bad")] public T Value = default!;
                [ConfigurationBinding("init")] public int InitOnly { get; init; }
                [AssetReference("../outside.asset")] public string Asset = "";
            }
            public static class Commands
            {
                [ConsoleCommand("duplicate")] public static void First() { }
                [ConsoleCommand("duplicate")] public static void Second() { }
            }
            [SystemDependency(typeof(Dependency))]
            public class System { }
            public class Dependency { }
            """);

        Assert.Contains(run.Diagnostics, static diagnostic => diagnostic.Id == "AIBOUCOMP005");
        Assert.Contains(run.Diagnostics, static diagnostic => diagnostic.Id == "AIBOUCOMP006");
        string generated = run.GeneratedSources.Single().SourceText.ToString();
        Assert.Contains("global::Example.System", generated);
        Assert.Contains("global::Example.Dependency", generated);
    }

    [Fact]
    public async Task AssetReferenceConsumer_RejectsRootEscape()
    {
        var pipeline = new AssetCookingPipeline();
        await Assert.ThrowsAsync<InvalidDataException>(() => pipeline.CookReferencesAsync(
            new GeneratedAssetReference[] { new("../outside.asset", "Example.Owner", "Asset") },
            Environment.CurrentDirectory,
            Environment.CurrentDirectory).AsTask());
    }

    [Fact]
    public async Task AssetReferenceConsumer_CooksGeneratedReferences()
    {
        string root = AppContext.BaseDirectory;
        var pipeline = new AssetCookingPipeline().Register(new CopyAssetCooker());
        string cookedPath = Path.Combine(root, "assets", "generated-feature.cooked");
        try
        {
            IReadOnlyList<AssetCookResult> results = await pipeline.CookReferencesAsync(
                GeneratedComponentFeatureRegistry.AssetReferences,
                root,
                root,
                forceRebuild: true);

            AssetCookResult result = Assert.Single(results);
            Assert.Equal("assets/generated-feature.asset", result.SourceRelativePath);
            Assert.Equal("assets/generated-feature.cooked", result.OutputRelativePath);
            Assert.True(File.Exists(cookedPath));
        }
        finally
        {
            if (File.Exists(cookedPath))
            {
                File.Delete(cookedPath);
            }
        }
    }

    [Fact]
    public void GeneratedNetworkCodec_RegistersAndRoundTripsExactDeltaBits()
    {
        Assert.True(GeneratedComponentMetadataRegistry.TryGetNetworkSerializer<GeneratedNetProbe>(out var serializer));
        Assert.NotNull(serializer);

        var registry = new NetComponentRegistry();
        registry.Register(serializer);
        Assert.Equal(1, registry.Count);
        Assert.NotEqual(2166136261u, registry.ProtocolHash);

        GeneratedNetProbe baseline = default;
        var current = new GeneratedNetProbe { Score = 0x01020304, Alive = true };
        ulong mask = serializer.ComputeChangeMask(in current, in baseline);
        Assert.Equal(3UL, mask);

        Span<byte> packet = stackalloc byte[8];
        var writer = new NetBitWriter(packet);
        serializer.WriteDelta(ref writer, in current, in baseline, mask);
        Assert.Equal(new byte[] { 0x27, 0x18, 0x10, 0x08, 0x00 }, packet[..writer.Flush()].ToArray());

        var reader = new NetBitReader(packet[..writer.ByteLength]);
        Assert.True(serializer.TryReadDelta(ref reader, in baseline, out GeneratedNetProbe decoded));
        Assert.Equal(current.Score, decoded.Score);
        Assert.Equal(current.Alive, decoded.Alive);
        Assert.False(reader.HasError);

        var truncated = new NetBitReader(packet[..1]);
        Assert.False(serializer.TryReadDelta(ref truncated, in baseline, out decoded));
        Assert.Equal(baseline, decoded);
        Assert.True(truncated.HasError);

        _ = serializer.ComputeChangeMask(in current, in baseline);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            var allocationFreeWriter = new NetBitWriter(packet);
            serializer.WriteDelta(ref allocationFreeWriter, in current, in baseline, mask);
            allocationFreeWriter.Flush();
            var allocationFreeReader = new NetBitReader(packet[..allocationFreeWriter.ByteLength]);
            _ = serializer.TryReadDelta(ref allocationFreeReader, in baseline, out _);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
    }

    [Component(Name = "NetProbe", Version = 7, GenerateNetworkCodec = true)]
    public struct GeneratedNetProbe
    {
        public int Score;
        public bool Alive;
    }

    [Component(Name = "GeneratedCodecProbe", Version = 2, GenerateCodec = true, GenerateEditorBindings = true)]
    public struct GeneratedCodecProbe
    {
        public int Count;
        public string Label { get; set; }
        [ComponentField(Transient = true)]
        public int TransientState;
    }

    [SystemDependency(typeof(GeneratedDependencySystem))]
    public sealed class GeneratedFeatureSystem { }

    public sealed class GeneratedDependencySystem { }

    public sealed class GeneratedFeatureBindingTarget
    {
        [MaterialBinding("roughness")]
        public float Roughness { get; set; }

        [ConfigurationBinding("render.max")]
        public int Maximum { get; set; }

        [AssetReference("assets/generated-feature.asset")]
        public string AssetPath = "";
    }

    public static class GeneratedFeatureCommands
    {
        public static int LastValue;
        public static string LastName = "";

        [ConsoleCommand("feature-set")]
        public static void Set(int value, string name)
        {
            LastValue = value;
            LastName = name;
        }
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
        => RunWithGenerators(source, new ComponentMetadataGenerator().AsSourceGenerator());

    private static GeneratorRun RunFeatures(string source)
        => RunWithGenerators(source, new ComponentFeatureMetadataGenerator().AsSourceGenerator());

    private static GeneratorRun RunWithGenerators(string source, params ISourceGenerator[] generators)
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
            generators,
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out ImmutableArray<Diagnostic> diagnostics);
        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        return new GeneratorRun(diagnostics, driver.GetRunResult().Results.Single().GeneratedSources);
    }

    private sealed record GeneratorRun(
        ImmutableArray<Diagnostic> Diagnostics,
        ImmutableArray<GeneratedSourceResult> GeneratedSources);

    private sealed class CopyAssetCooker : IAssetCooker
    {
        public string Name => "test-copy";
        public string AssetType => "test";
        public int Version => 1;

        public bool CanCook(string sourcePath) =>
            string.Equals(Path.GetExtension(sourcePath), ".asset", StringComparison.OrdinalIgnoreCase);

        public string GetCookedRelativePath(string sourceRelativePath) =>
            Path.ChangeExtension(sourceRelativePath, ".cooked").Replace('\\', '/');

        public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

        public ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(context.SourcePath, context.OutputPath, overwrite: true);
            long bytes = new FileInfo(context.SourcePath).Length;
            return ValueTask.FromResult(new AssetCookResult(
                context.SourceRelativePath,
                context.OutputRelativePath,
                bytes,
                bytes,
                UpToDate: false,
                Name));
        }
    }
}
