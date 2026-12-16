using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit tests for compile-time architectural analyzers in <c>Aibou.Analyzers</c> (<c>AIBOU001</c> and <c>AIBOU002</c>).
/// </summary>
public sealed class AibouAnalyzersTests
{
    private static readonly MetadataReference CoreLibReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        DiagnosticAnalyzer analyzer,
        string assemblyName,
        string source,
        string filePath = "Test.cs")
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, path: filePath);
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { tree },
            new[] { CoreLibReference },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create(analyzer));

        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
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
    [InlineData("Aibou.Rhi.D3D12")]
    [InlineData("Aibou.Rhi.WebGpu")]
    [InlineData("Aibou.Platform.Windows")]
    [InlineData("Aibou.Platform.Web")]
    [InlineData("Aibou.Audio.Windows")]
    [InlineData("Aibou.Audio.Web")]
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
            namespace Aibou.Rhi;

            public enum RhiBackend
            {
                /// <summary>Direct3D 12 backend.</summary>
                D3D12 = 0,
                /// <summary>WebGPU backend.</summary>
                WebGpu = 1,
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(
            new VendorLeakAnalyzer(),
            "Aibou.Rhi",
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
    public void RepoSources_ContainNoHardcodedAbsoluteFilesystemPaths()
    {
        string root = FindRepoRoot();
        string[] roots = ["src", "samples", "demos", "tests"];
        var offenders = new List<string>();
        foreach (string relRoot in roots)
        {
            string dir = Path.Combine(root, relRoot);
            if (!Directory.Exists(dir)) continue;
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
