using Aibou.ShaderToy.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;

internal static class DesktopCompletion
{
    private static readonly Lazy<AdhocWorkspace> Host = new(static () => new AdhocWorkspace());

    public static async Task<string[]> Complete(string source, int offset, CancellationToken cancellation)
    {
        var (compilation, tree, position) = ShaderCompilerService.EditorContext(source, offset);
        var project = Host.Value.CurrentSolution.AddProject("Live", "Live", LanguageNames.CSharp)
            .WithMetadataReferences(compilation.References);
        var document = project.AddDocument("Live.cs", tree.GetText(cancellation));
        var service = CompletionService.GetService(document) ?? throw new InvalidOperationException("Roslyn completion unavailable.");
        var list = await service.GetCompletionsAsync(document, position, cancellationToken: cancellation).ConfigureAwait(false);
        return list.ItemsList.Select(static item => item.DisplayText).Distinct(StringComparer.Ordinal).ToArray();
    }
}
