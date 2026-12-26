using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

/// <summary>
/// Reports <c>AIBOU004</c> when a backend shader language name (<c>HLSL</c>, <c>WGSL</c>, <c>GLSL</c>, <c>MSL</c>, <c>SPIRV</c>)
/// leaks into declared identifiers of a higher-level assembly outside the shader/RHI/rendering layers,
/// and <c>AIBOU082</c> when callers bypass module selection by reading generated language fields.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ShaderLanguageLeakAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU004";

    private static readonly DiagnosticDescriptor ArtifactRule = new DiagnosticDescriptor(
        "AIBOU082",
        title: "Compile a generated shader module instead of selecting a source language",
        messageFormat: "Use '{0}.Module' instead of '{0}.{1}' so the device or cooker selects the shader artifact",
        category: "Aibou.Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        DiagnosticId,
        title: "Backend shader language name leaked into higher-level assembly",
        messageFormat: "Assembly '{0}' must not expose backend shader language '{1}' in {2}; expose language-agnostic GeneratedShaderModule instead",
        category: "Aibou.Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Higher-level assemblies such as Aibou.Vfx, Aibou.UI, Aibou.World, and Aibou.Animation must expose language-agnostic GeneratedShaderModule rather than backend shader language properties like Hlsl or Wgsl.");

    private static readonly string[] BannedTerms =
    {
        "HLSL",
        "WGSL",
        "GLSL",
        "MSL",
        "SPIRV",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule, ArtifactRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(compilationContext =>
        {
            string assemblyName = compilationContext.Compilation.AssemblyName ?? string.Empty;
            if (IsExemptAssembly(assemblyName))
            {
                return;
            }

            compilationContext.RegisterSyntaxTreeAction(treeContext => AnalyzeTree(treeContext, assemblyName));
            var shaderAttribute = compilationContext.Compilation.GetTypeByMetadataName("Aibou.Shaders.AibouShaderAttribute");
            var particleAttribute = compilationContext.Compilation.GetTypeByMetadataName("Aibou.Vfx.AibouVfxAttribute");
            var gridAttribute = compilationContext.Compilation.GetTypeByMetadataName("Aibou.Vfx.AibouGridAttribute");
            if (shaderAttribute != null || particleAttribute != null || gridAttribute != null)
            {
                compilationContext.RegisterOperationAction(operationContext =>
                {
                    var reference = (IFieldReferenceOperation)operationContext.Operation;
                    IFieldSymbol field = reference.Field;
                    if (!field.IsConst || field.Name is not ("Hlsl" or "Wgsl") || field.Type.SpecialType != SpecialType.System_String)
                    {
                        return;
                    }
                    foreach (AttributeData attribute in field.ContainingType.GetAttributes())
                    {
                        if (attribute.AttributeClass is { } type &&
                            (SymbolEqualityComparer.Default.Equals(type, shaderAttribute) ||
                             SymbolEqualityComparer.Default.Equals(type, particleAttribute) ||
                             SymbolEqualityComparer.Default.Equals(type, gridAttribute)))
                        {
                            operationContext.ReportDiagnostic(Diagnostic.Create(
                                ArtifactRule, reference.Syntax.GetLocation(), field.ContainingType.Name, field.Name));
                            return;
                        }
                    }
                }, OperationKind.FieldReference);
            }
        });
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context, string assemblyName)
    {
        if (IsGeneratedFilePath(context.Tree.FilePath))
        {
            return;
        }

        SyntaxNode root = context.Tree.GetRoot(context.CancellationToken);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax typeDecl:
                    CheckIdentifier(context, assemblyName, typeDecl.Identifier, "a type declaration");
                    break;

                case DelegateDeclarationSyntax delegateDecl:
                    CheckIdentifier(context, assemblyName, delegateDecl.Identifier, "a delegate declaration");
                    break;

                case MethodDeclarationSyntax methodDecl:
                    CheckIdentifier(context, assemblyName, methodDecl.Identifier, "a method declaration");
                    break;

                case PropertyDeclarationSyntax propDecl:
                    CheckIdentifier(context, assemblyName, propDecl.Identifier, "a property declaration");
                    break;

                case FieldDeclarationSyntax fieldDecl:
                    foreach (VariableDeclaratorSyntax variable in fieldDecl.Declaration.Variables)
                    {
                        CheckIdentifier(context, assemblyName, variable.Identifier, "a field declaration");
                    }
                    break;

                case ParameterSyntax parameter:
                    CheckIdentifier(context, assemblyName, parameter.Identifier, "a parameter declaration");
                    break;
            }
        }
    }

    private static void CheckIdentifier(
        SyntaxTreeAnalysisContext context,
        string assemblyName,
        SyntaxToken identifier,
        string symbolKind)
    {
        string text = identifier.ValueText;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (TryFindBannedTerm(text, out string matchedTerm))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rule,
                identifier.GetLocation(),
                assemblyName,
                matchedTerm,
                symbolKind));
        }
    }

    private static bool IsExemptAssembly(string assemblyName)
    {
        if (string.IsNullOrEmpty(assemblyName))
        {
            return false;
        }

        return string.Equals(assemblyName, "Aibou.Shaders", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Rhi", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Rendering", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".D3D12", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".Vulkan", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".WebGpu", StringComparison.OrdinalIgnoreCase)
            || assemblyName.StartsWith("Aibou.Plugin.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGeneratedFilePath(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        string normalized = filePath!.Replace('\\', '/');
        return normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryFindBannedTerm(string text, out string matchedTerm)
    {
        for (int t = 0; t < BannedTerms.Length; t++)
        {
            string term = BannedTerms[t];
            int searchFrom = 0;
            while (searchFrom <= text.Length - term.Length)
            {
                int index = text.IndexOf(term, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    break;
                }

                int end = index + term.Length;
                if (IsStartBoundary(text, index) && IsEndBoundary(text, end))
                {
                    matchedTerm = term;
                    return true;
                }

                searchFrom = index + 1;
            }
        }

        matchedTerm = string.Empty;
        return false;
    }

    private static bool IsStartBoundary(string text, int index)
    {
        if (index == 0)
        {
            return true;
        }

        char prev = text[index - 1];
        if (!char.IsLetterOrDigit(prev))
        {
            return true;
        }

        char curr = text[index];
        return (char.IsLower(prev) && char.IsUpper(curr))
            || (char.IsDigit(prev) && char.IsLetter(curr));
    }

    private static bool IsEndBoundary(string text, int end)
    {
        if (end >= text.Length)
        {
            return true;
        }

        char next = text[end];
        if (!char.IsLetterOrDigit(next))
        {
            return true;
        }

        char prev = text[end - 1];
        if (char.IsUpper(next) && (char.IsLower(prev) || char.IsDigit(prev)))
        {
            return true;
        }

        if (char.IsUpper(next) && end + 1 < text.Length && char.IsLower(text[end + 1]))
        {
            return true;
        }

        return char.IsDigit(next) && char.IsLetter(prev);
    }
}
