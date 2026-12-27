using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Shaders.Generator
{
    /// <summary>Rejects registrations that require arbitrary game code to discover shader variants.</summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class PackagedGraphAnalyzer : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor RuntimeOnly = new(
            "AIBOU099", "Runtime-only shader graph registration",
            "Packaged games cannot register a runtime-only ShaderGraph. Save a ShaderGraphAsset as .aibougraph in Content and register the loaded asset instead.",
            "Aibou.Shaders", DiagnosticSeverity.Error, isEnabledByDefault: true);

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(RuntimeOnly);

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterCompilationStartAction(start =>
            {
                if (start.Compilation.SyntaxTrees.FirstOrDefault()?.Options is not CSharpParseOptions options ||
                    !options.PreprocessorSymbolNames.Contains("AIBOU_PACKAGED"))
                {
                    return;
                }

                var library = start.Compilation.GetTypeByMetadataName("Aibou.Rendering.Shaders.ShaderLibrary");
                var graph = start.Compilation.GetTypeByMetadataName("Aibou.RHI.Shaders.Graph.ShaderGraph");
                if (library is null || graph is null)
                {
                    return;
                }

                start.RegisterOperationAction(operation =>
                {
                    var method = ((IInvocationOperation)operation.Operation).TargetMethod;
                    if (method.Name == "RegisterShaderGraph" && method.Parameters.Length > 0 &&
                        SymbolEqualityComparer.Default.Equals(method.ContainingType, library) &&
                        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, graph))
                    {
                        operation.ReportDiagnostic(Diagnostic.Create(RuntimeOnly, operation.Operation.Syntax.GetLocation()));
                    }
                }, OperationKind.Invocation);
            });
        }
    }
}
