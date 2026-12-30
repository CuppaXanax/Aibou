using System.Collections.Immutable;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit tests for compile-time architectural analyzers in <c>Aibou.Analyzers</c> (<c>AIBOU001</c> and <c>AIBOU002</c>).
/// </summary>
public sealed class AibouAnalyzersTests
{
    [Fact]
    public async Task SystemSuspensionTraversesLambdasAndRecursiveHelpers()
    {
        const string source = """
            using System.Threading.Tasks;
            namespace Aibou.World;
            interface IWorldSystem { void Execute(); }
            sealed class SystemUnderTest : IWorldSystem
            {
                public void Execute() { Helper(); Helper(); }
                void Helper()
                {
                    System.Action action = async () => await Task.Delay(1);
                    Task.CompletedTask.Wait();
                    Task.CompletedTask.GetAwaiter().GetResult();
                    _ = Task.FromResult(42).Result;
                    System.Threading.Thread.Sleep(1);
                    Helper();
                }
                void Unrelated() => Task.CompletedTask.Wait();
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new SystemSuspensionAnalyzer(), "Game", source);
        Assert.Equal(6, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("AIBOU087", d.Id));
    }

    [Fact]
    public async Task ReentryIsRequiredOnAllPathsAfterExternalAwait()
    {
        const string source = """
            using System.Threading.Tasks;
            namespace Aibou.Core.Time { class FrameScheduler { public Task NextAsync() => Task.CompletedTask; } }
            namespace Aibou.World
            {
                class EntityWorld { public void Spawn() {} public void Set() {} }
                class Script
                {
                    async Task Run(EntityWorld world, Aibou.Core.Time.FrameScheduler frames, bool branch)
                    {
                        world.Spawn();
                        await Task.Delay(1).ConfigureAwait(false);
                        if (branch) await frames.NextAsync();
                        world.Set();
                        await frames.NextAsync();
                        world.Spawn();
                    }
                }
            }
            """;
        var diagnostic = Assert.Single(await RunAnalyzerAsync(new WorldReentryAnalyzer(), "Game", source));
        Assert.Equal("AIBOU088", diagnostic.Id);
        Assert.Contains("Set", diagnostic.GetMessage());
    }

    private static readonly MetadataReference CoreLibReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

    private static readonly MetadataReference LinqReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Linq.dll"));

    private static readonly MetadataReference RuntimeReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Runtime.dll"));

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        DiagnosticAnalyzer analyzer,
        string assemblyName,
        string source,
        string filePath = "Test.cs",
        ImmutableArray<AdditionalText> additionalFiles = default,
        AnalyzerConfigOptionsProvider? configOptionsProvider = null)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, path: filePath);
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { tree },
            new[] { CoreLibReference, LinqReference, RuntimeReference },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        ImmutableArray<AdditionalText> effectiveAdditionalFiles =
            additionalFiles.IsDefault ? ImmutableArray<AdditionalText>.Empty : additionalFiles;
        var analyzerOptions = configOptionsProvider is null
            ? new AnalyzerOptions(effectiveAdditionalFiles)
            : new AnalyzerOptions(effectiveAdditionalFiles, configOptionsProvider);
        var analyzerRunOptions = new CompilationWithAnalyzersOptions(
            analyzerOptions,
            onAnalyzerException: null,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: false);
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create(analyzer),
            analyzerRunOptions);

        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task ShaderLanguageLeakAnalyzer_RejectsGeneratedSourceAccessOnlyOutsideBackendLayers()
    {
        const string source = """
            using static Water;
            using Alias = Water;
            namespace Aibou.Shaders
            {
                public class AibouShaderAttribute : System.Attribute { }
            }
            namespace Aibou.VFX
            {
                public class AibouVFXAttribute : System.Attribute { }
                public class AibouGridAttribute : System.Attribute { }
            }
            [Aibou.VFX.AibouVFX]
            static class Mist { public const string Wgsl = "d"; }
            [Aibou.VFX.AibouGrid]
            static class Wind { public const string Hlsl = "e"; }
            [Aibou.Shaders.AibouShader]
            static class Water
            {
                public const string Hlsl = "a", Wgsl = "b";
                public static object Module => new object();
            }
            static class Other { public const string Hlsl = "c"; }
            static class Game
            {
                public static object[] Draw() => new object[] { Alias.Hlsl, Wgsl, Other.Hlsl, Water.Module, Mist.Wgsl, Wind.Hlsl };
            }
            """;
        var analyzer = new ShaderLanguageLeakAnalyzer();
        var game = await RunAnalyzerAsync(analyzer, "MyGame", source);
        Assert.Equal(4, game.Count(d => d.Id == "AIBOU082"));
        var renderer = await RunAnalyzerAsync(analyzer, "Aibou.Rendering", source);
        Assert.Empty(renderer);
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }

    private sealed class TestAnalyzerConfigOptionsProvider(string repositoryRoot) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _options = new TestAnalyzerConfigOptions(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.RepositoryRoot"] = repositoryRoot
            });

        public override AnalyzerConfigOptions GlobalOptions => _options;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class TestAnalyzerConfigOptions(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    [Fact]
    public async Task PolicyLiteralAnalyzer_FlagsAnonymousLimitsAndConfigurationKeysOnly()
    {
        const string source = """
            using System;
            class Config
            {
                const int Size = 256;
                const string Key = "NAMED_KEY";
                byte[] storage = new byte[4096];
                byte[] named = new byte[Size];
                void Read(int count)
                {
                    Span<int> chain = stackalloc int[64];
                    var key = Environment.GetEnvironmentVariable("INLINE_KEY");
                    var namedKey = Environment.GetEnvironmentVariable(Key);
                    int size = Math.Min(count, 128);
                    int limit = Math.Min(count, Size);
                    Console.WriteLine("ordinary message");
                }
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new PolicyLiteralAnalyzer(), "Aibou.Core", source);
        Assert.Equal(4, diagnostics.Count(d => d.Id == "AIBOU073"));
        Assert.Empty(await RunAnalyzerAsync(new PolicyLiteralAnalyzer(), "Aibou.Core", source, "Generated.g.cs"));
    }

    [Fact]
    public async Task PolicyLiteralAnalyzer_RejectsSubstitutionsForExistingBaselineEntries()
    {
        const string existingSource = """
            class Config
            {
                byte[] baseline = new byte[8];
            }
            """;
        const string repositoryRoot = @"C:\src\Aibou";
        const string sourcePath = @"C:\src\Aibou\src\Test.cs";
        var configOptions = new TestAnalyzerConfigOptionsProvider(repositoryRoot);
        Diagnostic existingDiagnostic = Assert.Single(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            existingSource,
            sourcePath,
            configOptionsProvider: configOptions));
        string fingerprint = Assert.IsType<string>(existingDiagnostic.Properties["PolicyFingerprint"]);
        string crlfSource = existingSource.Replace("\r\n", "\n").Replace("\n", "\r\n");
        const string reformattedSource = """
            class Config {
                // Trivia and line wrapping do not alter the identity.
                byte[] baseline = new byte [ 8 ];
            }
            """;
        Diagnostic crlfDiagnostic = Assert.Single(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            crlfSource,
            sourcePath,
            configOptionsProvider: configOptions));
        Diagnostic reformattedDiagnostic = Assert.Single(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            reformattedSource,
            sourcePath,
            configOptionsProvider: configOptions));

        Assert.Equal(existingDiagnostic.Id, crlfDiagnostic.Id);
        Assert.Equal(existingDiagnostic.Id, reformattedDiagnostic.Id);
        Assert.Equal(fingerprint, crlfDiagnostic.Properties["PolicyFingerprint"]);
        Assert.Equal(fingerprint, reformattedDiagnostic.Properties["PolicyFingerprint"]);
        var baseline = ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText(
            "policy-literal-baseline.txt",
            $"src/Test.cs|AIBOU073|{fingerprint}|1\n"));

        Assert.Empty(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            existingSource,
            sourcePath,
            baseline,
            configOptions));

        Assert.Empty(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            crlfSource,
            sourcePath,
            baseline,
            configOptions));
        Assert.Empty(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            reformattedSource,
            sourcePath,
            baseline,
            configOptions));

        const string substitutedSource = """
            class Config
            {
                byte[] baseline = new byte[16];
            }
            """;
        Diagnostic substituted = Assert.Single(await RunAnalyzerAsync(
            new PolicyLiteralAnalyzer(),
            "Aibou.Core",
            substitutedSource,
            sourcePath,
            baseline,
            configOptions));

        Assert.Equal("AIBOU073", substituted.Id);
        Assert.NotEqual(fingerprint, substituted.Properties["PolicyFingerprint"]);
        Assert.Contains("16", substituted.GetMessage());
    }

    [Fact]
    public async Task VendorLeakAnalyzer_FiresOnVendorCommentInNonVendorAssembly()
    {
        const string source = """
            namespace Aibou.Rendering;

            public sealed class RenderHelper
            {
                // D3D12 workaround for barrier promotion
                public void Run() { }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Rendering",
            source);

        Diagnostic diag = Assert.Single(diagnostics);
        Assert.Equal(VendorLeakAnalyzer.DiagnosticId, diag.Id);
        Assert.Contains("D3D12", diag.GetMessage());
    }

    [Fact]
    public async Task VendorLeakAnalyzer_FiresOnVendorTypeIdentifierInNonVendorAssembly()
    {
        const string source = """
            namespace Aibou.Rendering;

            public sealed class WebGpuHelper
            {
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Rendering",
            source);

        Diagnostic diag = Assert.Single(diagnostics);
        Assert.Equal(VendorLeakAnalyzer.DiagnosticId, diag.Id);
        Assert.Contains("WebGPU", diag.GetMessage());
    }

    [Theory]
    [InlineData("Aibou.RHI.D3D12")]
    [InlineData("Aibou.RHI.Vulkan")]
    [InlineData("Aibou.RHI.WebGpu")]
    [InlineData("Aibou.Platform.Windows")]
    [InlineData("Aibou.Platform.Linux")]
    [InlineData("Aibou.Platform.Web")]
    [InlineData("Aibou.Audio.XAudio2")]
    [InlineData("Aibou.Audio.Sdl3")]
    [InlineData("Aibou.Audio.WebAudio")]
    [InlineData("Aibou.Plugin.Jolt")]
    public async Task VendorLeakAnalyzer_DoesNotFireInExemptAssemblies(string assemblyName)
    {
        const string source = """
            namespace Aibou.Backend;

            // D3D12 / WebGPU / Win32 / XAudio2 / Emscripten backend implementation
            public sealed class WebGpuHelper
            {
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            assemblyName,
            source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task VendorLeakAnalyzer_AllowsExemptBackendDiscriminatorEnumsAndNonVendorIdentifiers()
    {
        const string source = """
            namespace Aibou.RHI;

            public enum RHIBackend
            {
                /// <summary>Direct3D 12 backend.</summary>
                D3D12 = 0,
                /// <summary>WebGPU backend.</summary>
                WebGpu = 1,
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.RHI",
            source);

        Assert.Empty(diagnostics);

        const string safeSource = """
            namespace Aibou.Content;

            public sealed class Importer
            {
                public int NodeIdxCounter { get; set; }
            }
            """;

        ImmutableArray<Diagnostic> safeDiagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Content",
            safeSource);

        Assert.Empty(safeDiagnostics);
    }

    [Fact]
    public async Task VendorLeakAnalyzer_SkipsGeneratedFiles()
    {
        const string source = """
            namespace Aibou.Rendering;

            // D3D12 generated file
            public sealed class WebGpuGeneratedHelper { }
            """;

        ImmutableArray<Diagnostic> genFileDiags = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Rendering",
            source,
            filePath: "Shaders.g.cs");
        Assert.Empty(genFileDiags);

        ImmutableArray<Diagnostic> objFileDiags = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Rendering",
            source,
            filePath: @"src\graphics\Aibou.Rendering\obj\Release\net11.0\Generated.cs");
        Assert.Empty(objFileDiags);
    }

    [Fact]
    public async Task OneTopLevelTypePerFileAnalyzer_FiresOnMultipleTopLevelTypes()
    {
        const string source = """
            namespace Aibou.Core;

            public sealed class FirstType { }

            public readonly struct SecondType { }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new OneTopLevelTypePerFileAnalyzer(),
            "Aibou.Core",
            source);

        Diagnostic diag = Assert.Single(diagnostics);
        Assert.Equal(OneTopLevelTypePerFileAnalyzer.DiagnosticId, diag.Id);
        Assert.Contains("SecondType", diag.GetMessage());
    }

    [Fact]
    public async Task OneTopLevelTypePerFileAnalyzer_AllowsSingleTypeWithNestedTypes()
    {
        const string source = """
            namespace Aibou.Core;

            public sealed class OuterType
            {
                public sealed class NestedClass { }
                public readonly struct NestedStruct { }
                public enum NestedEnum { A, B }
                public delegate void NestedDelegate();
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new OneTopLevelTypePerFileAnalyzer(),
            "Aibou.Core",
            source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task HardcodedPathAnalyzer_FiresOnWindowsAndUnixAbsolutePaths()
    {
        const string source = """
            namespace Aibou.Sample;

            public static class Paths
            {
                public const string WinBackslash = @"D:\gamedev\aibou\assets\Seed-san.vrm";
                public const string WinForward = "C:/Users/dev/project/file.bin";
                public const string MacHome = "/Users/dev/assets/model.glb";
                public const string LinuxHome = "/home/dev/assets/model.glb";
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new HardcodedPathAnalyzer(),
            "Aibou.Sample",
            source);

        Assert.Equal(4, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(HardcodedPathAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task HardcodedPathAnalyzer_AllowsRelativePathsUrisAndRegexes()
    {
        const string source = """
            namespace Aibou.Sample;

            public static class SafeStrings
            {
                public const string Relative = "assets/Seed-san.vrm";
                public const string Uri = "https://example.com/a/b";
                public const string VirtualScheme = "mem://avatar.vrm";
                public const string Regex = @"entries:\s*\[(?<body>.*?)\]";
                public const string RegexDigits = @"binding:\d+";
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new HardcodedPathAnalyzer(),
            "Aibou.Sample",
            source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_FlagsRawShaderLiteral()
    {
        const string source = """"
            namespace Aibou.Rendering;

            public static class UnsafeCode
            {
                public static string Source = """float4 main() : SV_Target { return 0; }""";
            }
            """";

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Rendering",
            source,
            filePath: @"src\graphics\Aibou.Rendering\UnsafeCode.cs");

        Assert.Contains(diagnostics, d => d.Id == "AIBOU006");
    }

    [Theory]
    [InlineData(@"tools\Aibou.Shaders.Generator\FunctionEmitter.cs")]
    [InlineData(@"src\graphics\Aibou.RHI\Shaders\Graph\ShaderGraphCompiler.cs")]
    public async Task SemanticAuditAnalyzer_ExemptsPlatformShaderEmittersFromRawLiteralRule(string filePath)
    {
        const string source = """"
            public static class ShaderSource
            {
                public const string Hlsl = """float4 main() : SV_Target { return 0; }""";
            }
            """";

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Rendering",
            source,
            filePath);

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AIBOU006");
    }

    [Theory]
    [InlineData("Aibou.World")]
    [InlineData("Aibou.Cinematics")]
    [InlineData("Aibou.Cinematics.Movie")]
    [InlineData("Aibou.Media")]
    [InlineData("Aibou.Plugin.FFmpeg")]
    [InlineData("Aibou.Compositing")]
    [InlineData("Aibou.Animation.Vector")]
    [InlineData("Aibou.Animation.Vector.Preview")]
    [InlineData("Aibou.Cinematics.Vector.Movie")]
    [InlineData("Aibou.Animation.MotionCapture")]
    [InlineData("Aibou.Animation.MotionCapture.Core")]
    public async Task SemanticAuditAnalyzer_EnforcesDeterministicAndAllocationFreeContracts(string assemblyName)
    {
        const string source = """
            namespace Aibou.Core.Diagnostics
            {
                public sealed class DeterministicAttribute : System.Attribute { }
                public sealed class AllocationFreeAttribute : System.Attribute { }
                public sealed class MustUseReturnValueAttribute : System.Attribute { }
                public sealed class HotPathAttribute : System.Attribute { }
                public sealed class FrameThreadOnlyAttribute : System.Attribute { }
                public sealed class WorldMutationAttribute : System.Attribute { }
            }

            public static class Simulation
            {
                [Aibou.Core.Diagnostics.Deterministic, Aibou.Core.Diagnostics.AllocationFree]
                public static int Step()
                {
                    var values = new int[1];
                    return System.DateTime.UtcNow.Millisecond + System.Random.Shared.Next() + values.Length;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            assemblyName,
            source);

        Assert.Contains(diagnostics, d => d.Id == "AIBOU011");
        Assert.Contains(diagnostics, d => d.Id == "AIBOU013");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_AllowsUnmarkedMethods()
    {
        const string source = """
            public static class OrdinaryCode
            {
                public static void Run()
                {
                    var values = new int[1];
                    _ = DateTime.UtcNow.Millisecond + Random.Shared.Next() + values.Length;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.World",
            source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_EnforcesThreadingAndFormattingContracts()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class HotPathAttribute : System.Attribute { }
                public sealed class FrameThreadOnlyAttribute : System.Attribute { }
                public sealed class AllocationFreeAttribute : System.Attribute { }
            }

            public static class Contracts
            {
                [Aibou.Core.Diagnostics.FrameThreadOnly]
                public static void WaitFor(Task<int> task)
                {
                    task.Wait();
                    _ = task.Result;
                }

                [Aibou.Core.Diagnostics.HotPath]
                public static void Tick(Task task)
                {
                    Thread.Sleep(1);
                    System.Action capture = () => task.GetHashCode();
                    lock (task) { }
                }

                [Aibou.Core.Diagnostics.AllocationFree]
                public static string Format(int[] values)
                {
                    object boxed = values.Length;
                    string text = $"{values.Length}";
                    return text + boxed;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        foreach (string id in new[] { "AIBOU010", "AIBOU011", "AIBOU016" })
        {
            Assert.Contains(diagnostics, d => d.Id == id);
        }
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_EnforcesPortableHostBoundariesAndSkipsGeneratedCode()
    {
        const string source = """
            namespace Aibou.Core.Diagnostics
            {
                public sealed class HotPathAttribute : System.Attribute { }
                public sealed class WorldMutationAttribute : System.Attribute { }
            }
            namespace Aibou.Core.Hosting { public interface IAibouServiceProvider { object GetService(); } }
            namespace Aibou.World { public class EntityWorld { public void Spawn() { } } }
            namespace Aibou.Platform.Windows { public class Window { } }
            public class Engine
            {
                public static int Current;
                public System.Collections.Generic.List<int> Handles { get; } = new();
                /// <summary>Performs the tick operation.</summary>
                [Aibou.Core.Diagnostics.HotPath]
                public void Tick(Aibou.Core.Hosting.IAibouServiceProvider services, Aibou.World.EntityWorld world)
                {
                    services.GetService();
                    world.Spawn();
                    System.Threading.Tasks.Task.Delay(10);
                    _ = new Aibou.Platform.Windows.Window();
                }
                [Aibou.Core.Diagnostics.WorldMutation]
                public void Commit(Aibou.World.EntityWorld world) => world.Spawn();
            }
            """;
        var analyzer = new SemanticAuditAnalyzer();
        var diagnostics = await RunAnalyzerAsync(analyzer, "Aibou.Core", source);
        foreach (string id in new[] { "AIBOU009", "AIBOU012", "AIBOU014", "AIBOU015", "AIBOU017", "AIBOU018", "AIBOU019" })
        {
            Assert.Single(diagnostics, d => d.Id == id);
        }

        Assert.Empty(await RunAnalyzerAsync(analyzer, "Aibou.Core", source, "Engine.g.cs"));
    }

    [Theory]
    [InlineData("/// <summary>TODO</summary>")]
    [InlineData("/// <summary>Performs the tick operation.")]
    [InlineData("/// <summary Performs the tick operation.")]
    [InlineData("/// <summary>Performs the <see cref=\"System.Object\"/> tick operation.</summary>")]
    public async Task SemanticAuditAnalyzer_FlagsPlaceholderDocumentationEvenWhenXmlIsMangled(string documentation)
    {
        string source = $$"""
            {{documentation}}
            public sealed class Engine { }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.Single(diagnostics, diagnostic => diagnostic.Id == "AIBOU019");
    }

    [Fact]
    public async Task PlaceholderMarkersDoNotMatchPartsOfSymbolNames()
    {
        const string source = """
            public class FixedPoint
            {
                /// <summary>Converts the value for display.</summary>
                public double ToDouble() => 0;
                /// <summary>TODO: describe rounding.</summary>
                public int Round() => 0;
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), "Aibou.Core", source);
        var marker = Assert.Single(diagnostics, d => d.Id == "AIBOU019");
        Assert.Contains("Round", marker.GetMessage());
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_IgnoresMetadataValueTypesAndNonCapturingCallbacks()
    {
        const string source = """
            namespace Aibou.Core.Diagnostics
            {
                public sealed class HotPathAttribute : System.Attribute { }
                public sealed class AllocationFreeAttribute : System.Attribute { }
            }
            public static class Loop
            {
                [Aibou.Core.Diagnostics.AllocationFree]
                public static System.Guid Make() => new System.Guid();
                [Aibou.Core.Diagnostics.HotPath]
                public static System.Action Callback() => static () => { };
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), "Aibou.Core", source);
        Assert.DoesNotContain(diagnostics, d => d.Id is "AIBOU011" or "AIBOU016");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_FindsAllocationSourcesInAllocationFreeMethods()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class AllocationFreeAttribute : System.Attribute { }
            }
            public static class AllocationSources
            {
                private static void Accept(params int[] values) { }

                [Aibou.Core.Diagnostics.AllocationFree]
                public static void Build(int value, List<int> values)
                {
                    Accept(value, value + 1);
                    object boxed = value;
                    Action capture = () => _ = value;
                    _ = new[] { value }.Where(static item => item > 0).ToArray();
                    values.Add(value);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        var allocations = diagnostics.Where(d => d.Id == "AIBOU011")
            .Select(d => source.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)).ToArray();
        Assert.Contains("Accept(value, value + 1)", allocations);
        Assert.Contains("value", allocations);
        Assert.Contains("() => _ = value", allocations);
        Assert.Contains("new[] { value }", allocations);
        Assert.Contains(allocations, expression => expression.EndsWith(".ToArray()", StringComparison.Ordinal));
        Diagnostic growth = Assert.Single(diagnostics, diagnostic => diagnostic.Id == "AIBOU060");
        Assert.Equal(DiagnosticSeverity.Info, growth.Severity);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_DistinguishesCachedCallbacksAndBoxing()
    {
        const string source = """
            namespace Aibou.Core.Diagnostics { public sealed class AllocationFreeAttribute : System.Attribute { } }
            public class Callbacks
            {
                static void Callback() { }
                [Aibou.Core.Diagnostics.AllocationFree]
                public void Run(int n)
                {
                    System.Action a = Callback;
                    System.Action b = static () => { };
                    long widened = n;
                    object boxed = n;
                }
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), "Aibou.Core", source);
        var boxing = Assert.Single(diagnostics, d => d.Id == "AIBOU011");
        Assert.Equal(source.LastIndexOf("n;", StringComparison.Ordinal), boxing.Location.SourceSpan.Start);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_SeparatesShaderBindingsFromHostState()
    {
        const string source = """
            namespace Aibou.Shaders { public sealed class ShaderBindingAttribute : System.Attribute { } }
            internal class State
            {
                [Aibou.Shaders.ShaderBinding] public static int Shader;
                public static int Host;
                public System.Collections.Generic.List<int> Items { get; } = new();
            }
            """;
        var diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), "Aibou.Core", source);
        var host = Assert.Single(diagnostics, d => d.Id == "AIBOU012");
        Assert.Equal(source.IndexOf("Host", StringComparison.Ordinal), host.Location.SourceSpan.Start);
        Assert.DoesNotContain(diagnostics, d => d.Id == "AIBOU017");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_DoesNotFlagEmptyOrReusedParamsArrays()
    {
        const string source = """
            using System.Collections.Generic;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class AllocationFreeAttribute : System.Attribute { }
            }
            public static class ParamsArrays
            {
                private static void Accept(params int[] values) { }

                [Aibou.Core.Diagnostics.AllocationFree]
                public static void Safe(int[] values)
                {
                    Accept();
                    Accept(values);
                }

                public static void Unmarked(List<int> values)
                {
                    values.Add(1);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id is "AIBOU011" or "AIBOU060");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_FindsNondeterministicRandomAndUnorderedIteration()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class DeterministicAttribute : System.Attribute { }
            }
            public static class Determinism
            {
                [Aibou.Core.Diagnostics.Deterministic]
                public static int Unsafe(HashSet<int> values)
                {
                    int sum = 0;
                    foreach (int value in values)
                    {
                        sum += value;
                    }
                    return sum + Random.Shared.Next() + new Random(123).Next() + new Random().Next() + Guid.NewGuid().GetHashCode();
                }

                [Aibou.Core.Diagnostics.Deterministic]
                public static int Safe(int[] values)
                {
                    int sum = 0;
                    foreach (int value in values)
                    {
                        sum += value;
                    }
                    return sum;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.True(diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU013") >= 4);

        const string safeSource = """
            namespace Aibou.Core.Diagnostics
            {
                public sealed class DeterministicAttribute : System.Attribute { }
            }
            public static class Determinism
            {
                [Aibou.Core.Diagnostics.Deterministic]
                public static int Safe(int[] values)
                {
                    int sum = 0;
                    foreach (int value in values)
                    {
                        sum += value;
                    }
                    return sum;
                }
            }
            """;
        ImmutableArray<Diagnostic> safeDiagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            safeSource);
        Assert.DoesNotContain(safeDiagnostics, diagnostic => diagnostic.Id == "AIBOU013");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_FlagsSeededRandomAcrossRuntimeBoundaries()
    {
        const string source = """
            using System;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class DeterministicAttribute : System.Attribute { }
            }
            public static class Determinism
            {
                [Aibou.Core.Diagnostics.Deterministic]
                public static int Seeded() => new Random(42).Next();
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU013"
            && diagnostic.GetMessage().Contains("Random", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_RespectsDiscardOwnershipAndTaskRunFrameDomain()
    {
        const string source = """
            using System.Threading.Tasks;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class FrameThreadOnlyAttribute : System.Attribute { }
            }
            public static class AsyncWork
            {
                public static async void EventHandler() { await Task.Yield(); }
                public static void Start()
                {
                    Task.Run(static () => { });
                    _ = CompleteAsync();
                }
                [Aibou.Core.Diagnostics.FrameThreadOnly]
                public static void StartInFrame()
                {
                    Task.Run(static () => { });
                }
                public static void StoreTask()
                {
                    Task _ = Task.CompletedTask;
                    _ = CompleteAsync();
                }
                private static Task CompleteAsync() => Task.CompletedTask;
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU014"));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU014"
            && diagnostic.GetMessage().Contains("Run", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU014"
            && diagnostic.GetMessage().Contains("CompleteAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_UsesSymbolIdentityForBackendAliases()
    {
        const string source = """
            using Device = Aibou.RHI.IRHIDevice;
            namespace Aibou.RHI
            {
                public interface IRHIDevice { string BackendName { get; } }
            }

            public static class Dispatch
            {
                public static string Read(Device device) => device.BackendName;
                public static bool Select(Device device) => device.BackendName == "WebGPU";
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Rendering",
            source);

        Diagnostic diag = Assert.Single(diagnostics);
        Assert.Equal("AIBOU007", diag.Id);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_RequiresMandatoryResultsAndSuppressionsJustification()
    {
        const string source = """
            using System.Diagnostics.CodeAnalysis;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class MustUseReturnValueAttribute : System.Attribute { }
            }

            public static class Api
            {
                [Aibou.Core.Diagnostics.MustUseReturnValue]
                public static bool TryGet() => true;

                [SuppressMessage("Aibou", "AIBOU999")]
                public static void MissingJustification() { }

                [SuppressMessage("Aibou", "AIBOU999", Justification = "documented")]
                public static void Justified() { }

                public static void Run()
                {
                    TryGet();
                    _ = TryGet();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.Core",
            source);

        Assert.Single(diagnostics, d => d.Id == "AIBOU008");
        Assert.Single(diagnostics, d => d.Id == "AIBOU020");
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_DeterministicRuleAcceptsAliasedNonClockProperties()
    {
        const string source = """
            using Clock = System.DateTime;
            namespace Aibou.Core.Diagnostics
            {
                public sealed class DeterministicAttribute : System.Attribute { }
            }

            public static class Simulation
            {
                [Aibou.Core.Diagnostics.Deterministic]
                public static int Step(int value) => value + Clock.DaysInMonth(2026, 12);
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new SemanticAuditAnalyzer(),
            "Aibou.World",
            source);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AIBOU013");
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Slow)]
    public void RepoSources_ContainNoHardcodedAbsoluteFilesystemPaths()
    {
        string root = FindRepoRoot();
        string[] roots = ["src", "samples", "demos", "tests"];
        var offenders = new List<string>();
        foreach (string relRoot in roots)
        {
            string dir = Path.Combine(root, relRoot);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith("AibouAnalyzersTests.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file);
                foreach (SyntaxToken token in tree.GetRoot().DescendantTokens(descendIntoTrivia: false))
                {
                    if (token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                        || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        if (HardcodedPathAnalyzer.TryFindHardcodedPath(token.ValueText, out string matched))
                        {
                            int line = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                            offenders.Add($"{relative}({line}): {matched}");
                        }
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Hardcoded absolute filesystem paths are banned (AIBOU005):" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static string FindRepoRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Aibou.slnx")))
            {
                return dir.FullName;
            }
        }
        throw new InvalidOperationException("Could not locate Aibou.slnx.");
    }
}
