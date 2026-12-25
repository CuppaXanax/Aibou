using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aibou.Shaders.Generator
{
    internal static class SurfaceResourceUsage
    {
        public static bool UsesCustom0(IMethodSymbol root, Compilation compilation)
        {
            var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            return Visit(root);

            bool Visit(IMethodSymbol method)
            {
                method = method.OriginalDefinition;
                if (!visited.Add(method))
                {
                    return false;
                }

                foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
                {
                    if (reference.GetSyntax() is not MethodDeclarationSyntax declaration)
                    {
                        continue;
                    }

                    SemanticModel model = compilation.GetSemanticModel(declaration.SyntaxTree);
                    foreach (InvocationExpressionSyntax invocation in declaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol target)
                        {
                            continue;
                        }

                        if (target.Name == "SampleCustom0" &&
                            target.ContainingType.ToDisplayString() == "Aibou.Shaders.SurfaceResources")
                        {
                            return true;
                        }

                        if (target.IsStatic && target.MethodKind == MethodKind.Ordinary &&
                            target.DeclaringSyntaxReferences.Length > 0 && Visit(target))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }
    }
}
