using Aibou.Shaders.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PackagedGraphAnalyzerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyPackagedRawGraphRegistrationsAreRejected(bool packaged)
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using Aibou.Rendering.Shaders;
            using Aibou.RHI.Shaders.Graph;
            class Game
            {
                void Register(ShaderLibrary library, ShaderGraph graph, ShaderGraphAsset asset)
                {
                    library.RegisterShaderGraph(graph);
                    library.RegisterShaderGraph(asset);
                }
            }
            """, new CSharpParseOptions(preprocessorSymbols: packaged ? ["AIBOU_PACKAGED"] : []));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
                "Aibou.Rendering.dll" or "Aibou.RHI.dll" or "Aibou.Core.dll" or "Aibou.Shaders.dll")
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Game", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var diagnostics = await compilation.WithAnalyzers([new PackagedGraphAnalyzer()]).GetAnalyzerDiagnosticsAsync();
        if (packaged)
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal("AIBOU099", diagnostic.Id);
            Assert.Equal("library.RegisterShaderGraph(graph)", tree.GetText().ToString(diagnostic.Location.SourceSpan));
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }
}
