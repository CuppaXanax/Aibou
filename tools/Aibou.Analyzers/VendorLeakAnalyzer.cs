using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

/// <summary>
/// Reports <c>AIBOU001</c> when a vendor or graphics/audio/platform backend name leaks into comments or declared
/// identifiers of a vendor-agnostic Aibou assembly.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class VendorLeakAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU001";

    private static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        DiagnosticId,
        title: "Vendor or backend name leaked into vendor-agnostic assembly",
        messageFormat: "Vendor-agnostic assembly '{0}' must not reference vendor/backend name '{1}' in {2}",
        category: "Aibou.Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Core, RHI, Rendering, World, Audio, and Platform abstraction assemblies must remain vendor- and backend-agnostic.");

    private static readonly string[] BannedTerms =
    {
        "D3D12",
        "Direct3D",
        "DirectX",
        "WebGPU",
        "Vulkan",
        "OpenGL",
        "XAudio2",
        "Win32",
        "DXC",
        "DXIL",
        "Emscripten",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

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
        });
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context, string assemblyName)
    {
        if (IsGeneratedFilePath(context.Tree.FilePath))
        {
            return;
        }

        SyntaxNode root = context.Tree.GetRoot(context.CancellationToken);

        foreach (SyntaxTrivia trivia in root.DescendantTrivia(descendIntoTrivia: false))
        {
            SyntaxKind kind = trivia.Kind();
            if (kind != SyntaxKind.SingleLineCommentTrivia
                && kind != SyntaxKind.MultiLineCommentTrivia
                && kind != SyntaxKind.SingleLineDocumentationCommentTrivia
                && kind != SyntaxKind.MultiLineDocumentationCommentTrivia)
            {
                continue;
            }

            if (IsOnExemptEnumMember(trivia))
            {
                continue;
            }

            string text = trivia.ToFullString();
            if (TryFindBannedTerm(text, out string matchedTerm))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Rule,
                    trivia.GetLocation(),
                    assemblyName,
                    matchedTerm,
                    "a comment"));
            }
        }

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

                case EventDeclarationSyntax eventDecl:
                    CheckIdentifier(context, assemblyName, eventDecl.Identifier, "an event declaration");
                    break;

                case FieldDeclarationSyntax fieldDecl:
                    foreach (VariableDeclaratorSyntax variable in fieldDecl.Declaration.Variables)
                    {
                        CheckIdentifier(context, assemblyName, variable.Identifier, "a field declaration");
                    }
                    break;

                case EventFieldDeclarationSyntax eventFieldDecl:
                    foreach (VariableDeclaratorSyntax variable in eventFieldDecl.Declaration.Variables)
                    {
                        CheckIdentifier(context, assemblyName, variable.Identifier, "an event field declaration");
                    }
                    break;

                case EnumMemberDeclarationSyntax enumMember:
                    if (!IsExemptEnumMember(enumMember))
                    {
                        CheckIdentifier(context, assemblyName, enumMember.Identifier, "an enum member declaration");
                    }
                    break;

                case ParameterSyntax parameter:
                    CheckIdentifier(context, assemblyName, parameter.Identifier, "a parameter declaration");
                    break;

                case TypeParameterSyntax typeParameter:
                    CheckIdentifier(context, assemblyName, typeParameter.Identifier, "a type parameter declaration");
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

        return assemblyName.EndsWith(".D3D12", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".Vulkan", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".WebGpu", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".Windows", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Platform.Linux", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Audio.XAudio2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Audio.Sdl3", StringComparison.OrdinalIgnoreCase)
            || string.Equals(assemblyName, "Aibou.Audio.WebAudio", StringComparison.OrdinalIgnoreCase)
            || assemblyName.EndsWith(".Web", StringComparison.OrdinalIgnoreCase)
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
            || normalized.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOnExemptEnumMember(SyntaxTrivia trivia)
    {
        SyntaxNode? parent = trivia.Token.Parent;
        while (parent != null)
        {
            if (parent is EnumMemberDeclarationSyntax enumMember)
            {
                return IsExemptEnumMember(enumMember);
            }

            if (parent is EnumDeclarationSyntax)
            {
                return false;
            }

            parent = parent.Parent;
        }

        return false;
    }

    private static bool IsExemptEnumMember(EnumMemberDeclarationSyntax enumMember)
    {
        if (enumMember.Parent is EnumDeclarationSyntax enumDecl)
        {
            string enumName = enumDecl.Identifier.ValueText;
            return string.Equals(enumName, "RhiBackend", StringComparison.Ordinal)
                || string.Equals(enumName, "ShaderLanguage", StringComparison.Ordinal)
                || string.Equals(enumName, "ShaderTargets", StringComparison.Ordinal);
        }

        return false;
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
