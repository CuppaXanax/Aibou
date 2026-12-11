using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Suppresses "field is never assigned" warnings for shader resources and constant buffers, which are bound by the GPU rather than assigned in C#.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ShaderFieldSuppressor : DiagnosticSuppressor
    {
        private static readonly SuppressionDescriptor NeverAssigned = new SuppressionDescriptor("AIBOUSPR0649", "CS0649", "Shader globals are bound by the GPU, not assigned in C#.");
        private static readonly SuppressionDescriptor NeverUsed = new SuppressionDescriptor("AIBOUSPR0169", "CS0169", "Shader globals are bound by the GPU, not assigned in C#.");

        /// <inheritdoc />
        public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.Create(NeverAssigned, NeverUsed);

        /// <inheritdoc />
        public override void ReportSuppressions(SuppressionAnalysisContext context)
        {
            foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
            {
                SyntaxTree? tree = diagnostic.Location.SourceTree;
                if (tree is null)
                {
                    continue;
                }

                SyntaxNode node = tree.GetRoot(context.CancellationToken).FindNode(diagnostic.Location.SourceSpan);
                SemanticModel model = context.GetSemanticModel(tree);
                if (model.GetDeclaredSymbol(node, context.CancellationToken) is IFieldSymbol field
                    && IsShaderField(field, context.CancellationToken))
                {
                    context.ReportSuppression(Suppression.Create(diagnostic.Id == "CS0649" ? NeverAssigned : NeverUsed, diagnostic));
                }
            }
        }

        private static bool IsShaderField(IFieldSymbol field, CancellationToken cancellationToken)
        {
            if (field.IsStatic)
            {
                return IsShaderContainer(field.ContainingType, cancellationToken);
            }

            // Instance fields of shader structs nested in a shader class are populated by the GPU (vertex inputs, varyings, cbuffer members).
            if (field.ContainingType is not { TypeKind: TypeKind.Struct } structType)
            {
                return false;
            }

            for (INamedTypeSymbol? outer = structType.ContainingType; outer is not null; outer = outer.ContainingType)
            {
                if (IsShaderContainer(outer, cancellationToken))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsShaderContainer(INamedTypeSymbol? type, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type is null)
            {
                return false;
            }

            foreach (AttributeData attribute in type.GetAttributes())
            {
                INamedTypeSymbol? attributeClass = attribute.AttributeClass;
                if (attributeClass is not null
                    && (attributeClass.Name == "AibouShaderAttribute" || attributeClass.Name == "ShaderModuleAttribute")
                    && attributeClass.ContainingNamespace?.ToDisplayString() == "Aibou.Shaders")
                {
                    return true;
                }
            }

            return false;
        }
    }
}
