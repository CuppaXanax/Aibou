using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ShaderBoundaryAnalyzerTests
{
    private static readonly MetadataReference[] References =
    [
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll")),
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Linq.dll")),
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Runtime.dll")),
    ];

    private const string ApiStubs = """
        namespace Aibou.Shaders
        {
            public enum ShaderLanguage { Hlsl, Wgsl }
            public sealed class GeneratedShaderArtifact
            {
                public ShaderLanguage Language => default;
                public string Source => "";
                public string LogicalPath => "";
                public string Profile => "";
                public object Bindings => new object();
                public object EntryIds => new object();
            }
            public sealed class GeneratedShaderModule
            {
                public GeneratedShaderArtifact[] Artifacts => [];
                public object Targets => new object();
                public GeneratedShaderArtifact GetArtifact(ShaderLanguage language) => null!;
                public bool TryGetArtifact(ShaderLanguage language, out GeneratedShaderArtifact artifact) => throw null!;
                public bool TrySelectArtifact(ShaderLanguage language) => false;
                public bool TryResolveEntry() => false;
            }
            [System.AttributeUsage(System.AttributeTargets.Field)]
            public sealed class ShaderBindingAttribute(int group, int slot) : System.Attribute
            {
                public int Register { get; set; }
                public int Space { get; set; }
            }
            public struct ShaderBindingEntry
            {
                public ShaderBindingEntry(uint group, uint binding) { }
            }
        }
        namespace Aibou.RHI
        {
            public interface IShaderCompiler { }
            public sealed class TestCompiler : IShaderCompiler { }
            public sealed class D3D12RHIOptions { public IShaderCompiler ShaderCompiler { get; set; } = null!; }
            public struct RHIShaderBinding { public RHIShaderBinding() { } }
            public struct RHIBindGroupLayoutEntry { public RHIBindGroupLayoutEntry() { } }
            public sealed class RHIShaderLayout(params RHIShaderBinding[] bindings) { }
        }
        namespace Aibou.Rendering.Shaders
        {
            public struct ShaderPermutationKey { public ShaderPermutationKey() { } }
            public struct ShaderVariantKey { public ShaderVariantKey() { } }
            public struct PipelineVariantKey { public PipelineVariantKey() { } }
            public static class ShaderVariantPlanner { public static void Normalize() { } }
            public sealed class ShaderVariantCache
            {
                public void GetOrCompile() { }
                public void CompileFresh() { }
            }
            public sealed class PipelineVariantCache { public void Get() { } }
        }
        namespace Microsoft.Extensions.DependencyInjection
        {
            public static class ServiceCollectionServiceExtensions
            {
                public static object AddSingleton<TService>(this object services, System.Func<object, TService> factory) => services;
                public static object AddSingleton(this object services, System.Type serviceType, System.Type implementationType) => services;
            }
        }
        namespace Aibou.Core.Hosting
        {
            public sealed class AibouHostBuilder
            {
                public AibouHostBuilder AddSingleton<TService>(System.Func<object, TService> factory) => this;
            }
        }
        """;

    [Fact]
    public async Task ArtifactSelection_RejectsDirectMethodsAndArtifactInspection()
    {
        const string source = """
            using GeneratedModule = Aibou.Shaders.GeneratedShaderModule;
            using Aibou.Shaders;
            class Game
            {
                void Draw(GeneratedModule module)
                {
                    var selected = module.GetArtifact(ShaderLanguage.Hlsl);
                    module.TryGetArtifact(ShaderLanguage.Wgsl, out _);
                    module.TrySelectArtifact(ShaderLanguage.Hlsl);
                    var all = module.Artifacts;
                    var source = all[0].Source;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAsync(source);

        Assert.Equal(5, diagnostics.Count(d => d.Id == ShaderBoundaryAnalyzer.ArtifactSelectionDiagnosticId));
    }

    [Fact]
    public async Task PhysicalBinding_RejectsRegisterSpaceAndManualRHILayouts()
    {
        const string source = """
            using Aibou.RHI;
            using ShaderBinding = Aibou.Shaders.ShaderBindingAttribute;
            class Game
            {
                [ShaderBinding(0, 1, Register = 3, Space = 2)]
                public int Resource;
                void Build()
                {
                    _ = new RHIShaderBinding();
                    _ = new RHIBindGroupLayoutEntry();
                    _ = new RHIShaderLayout(new RHIShaderBinding());
                    _ = new Aibou.Shaders.ShaderBindingEntry(0, 1);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAsync(source);

        Assert.Equal(7, diagnostics.Count(d => d.Id == ShaderBoundaryAnalyzer.PhysicalBindingDiagnosticId));
    }

    [Fact]
    public async Task VariantConstruction_RejectsKeysPlannerAndDirectCompilation()
    {
        const string source = """
            using Aibou.Rendering.Shaders;
            using VariantPlanner = Aibou.Rendering.Shaders.ShaderVariantPlanner;
            class Game
            {
                void Build()
                {
                    _ = new ShaderPermutationKey();
                    _ = new ShaderVariantKey();
                    _ = new PipelineVariantKey();
                    VariantPlanner.Normalize();
                    new ShaderVariantCache().GetOrCompile();
                    new PipelineVariantCache().Get();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAsync(source);

        Assert.Equal(6, diagnostics.Count(d => d.Id == ShaderBoundaryAnalyzer.UndeclaredVariantDiagnosticId));
    }

    [Fact]
    public async Task PackagedGame_RejectsCompilerRegistrationAndOptionsInjection()
    {
        const string source = """
            using Aibou.RHI;
            using Aibou.Core.Hosting;
            using Microsoft.Extensions.DependencyInjection;
            class Game
            {
                void Configure(object services)
                {
                    services.AddSingleton<IShaderCompiler>(_ => new TestCompiler());
                    _ = new D3D12RHIOptions { ShaderCompiler = new TestCompiler() };
                    _ = new D3D12RHIOptions { ShaderCompiler = null };
                    services.AddSingleton(typeof(IShaderCompiler), typeof(TestCompiler));
                    new AibouHostBuilder().AddSingleton<IShaderCompiler>(_ => new TestCompiler());
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAsync(source, packaged: true);

        Assert.Equal(4, diagnostics.Count(d => d.Id == ShaderBoundaryAnalyzer.PackagedCompilerDiagnosticId));
    }

    [Fact]
    public async Task ContractDeclarationsAndAdvancedTestsRemainAllowed()
    {
        const string source = """
            using Aibou.Shaders;
            class ShaderContract
            {
                [ShaderBinding(0, 1)]
                public int Resource;
                void Resolve(GeneratedShaderModule module)
                {
                    module.TryResolveEntry();
                    ShaderLanguage language = ShaderLanguage.Hlsl;
                }
            }
            """;

        Assert.Empty(await RunAsync(source));

        const string lowLevelSource = """
            using Aibou.RHI;
            class LowLevelFixture
            {
                void Build()
                {
                    _ = new RHIShaderBinding();
                    _ = new D3D12RHIOptions { ShaderCompiler = new TestCompiler() };
                }
            }
            """;
        Assert.Empty(await RunAsync(lowLevelSource, assemblyName: "Aibou.Rendering"));
    }

    [Fact]
    public async Task CompilerRegistration_IsAllowedOutsidePackagedMode()
    {
        const string source = """
            using Aibou.RHI;
            using Microsoft.Extensions.DependencyInjection;
            class DevelopmentGame
            {
                void Configure(object services)
                {
                    services.AddSingleton<IShaderCompiler>(_ => new TestCompiler());
                    _ = new D3D12RHIOptions { ShaderCompiler = new TestCompiler() };
                }
            }
            """;

        Assert.Empty(await RunAsync(source));
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAsync(
        string source,
        string assemblyName = "Game",
        bool packaged = false)
    {
        CSharpParseOptions parseOptions = packaged
            ? new CSharpParseOptions(preprocessorSymbols: ["AIBOU_PACKAGED"])
            : CSharpParseOptions.Default;
        SyntaxTree[] trees =
        [
            CSharpSyntaxTree.ParseText(ApiStubs, parseOptions, path: "ShaderApi.cs"),
            CSharpSyntaxTree.ParseText(source, parseOptions, path: "Game.cs"),
        ];
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new ShaderBoundaryAnalyzer()));
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }
}
