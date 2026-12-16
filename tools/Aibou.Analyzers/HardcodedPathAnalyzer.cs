using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

/// <summary>
/// Reports <c>AIBOU005</c> when a non-generated C# source file contains a hardcoded machine-specific
/// absolute filesystem path (such as <c>D:\gamedev\...</c>, <c>C:\Users\...</c>, <c>/Users/...</c>, or <c>/home/...</c>).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HardcodedPathAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU005";

    private static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        DiagnosticId,
        title: "Hardcoded absolute filesystem path is not allowed",
        messageFormat: "Hardcoded absolute path '{0}' is not portable; resolve paths relative to AppContext.BaseDirectory, repository root, or an IContentProvider instead",
        category: "Aibou.Portability",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Source files must not embed machine-specific absolute filesystem paths such as drive-letter paths or user home directories.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        if (IsGeneratedFilePath(context.Tree.FilePath))
        {
            return;
        }

        SyntaxNode root = context.Tree.GetRoot(context.CancellationToken);
        foreach (SyntaxToken token in root.DescendantTokens(descendIntoTrivia: false))
        {
            if (!IsStringToken(token))
            {
                continue;
            }

            string value = token.ValueText;
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (TryFindHardcodedPath(value, out string matched))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, token.GetLocation(), matched));
            }
        }
    }

    private static bool IsStringToken(SyntaxToken token)
    {
        SyntaxKind kind = token.Kind();
        return kind == SyntaxKind.StringLiteralToken
            || kind == SyntaxKind.SingleLineRawStringLiteralToken
            || kind == SyntaxKind.MultiLineRawStringLiteralToken
            || kind == SyntaxKind.Utf8StringLiteralToken
            || kind == SyntaxKind.Utf8SingleLineRawStringLiteralToken
            || kind == SyntaxKind.Utf8MultiLineRawStringLiteralToken
            || kind == SyntaxKind.InterpolatedStringTextToken;
    }

    public static bool TryFindHardcodedPath(string text, out string matched)
    {
        int len = text.Length;
        for (int i = 0; i < len; i++)
        {
            char c = text[i];

            // Windows drive-letter path: e.g., C:\..., D:/...
            if (IsAsciiLetter(c) && i + 2 < len && text[i + 1] == ':')
            {
                char sep = text[i + 2];
                if ((sep == '\\' || sep == '/') && (i == 0 || !IsWordChar(text[i - 1])))
                {
                    if (i + 3 < len && IsDrivePathContinuation(text, i + 3, sep))
                    {
                        matched = ExtractSnippet(text, i);
                        return true;
                    }
                }
            }

            // Unix user home directories: /Users/<name> or /home/<name>
            if (c == '/' && (i == 0 || !IsWordChar(text[i - 1])))
            {
                if (StartsWithOrdinal(text, i, "/Users/") || StartsWithOrdinal(text, i, "/home/"))
                {
                    matched = ExtractSnippet(text, i);
                    return true;
                }
            }
        }

        matched = string.Empty;
        return false;
    }

    private static bool IsDrivePathContinuation(string text, int index, char sep)
    {
        char ch = text[index];
        if (!IsPathStartChar(ch))
        {
            return false;
        }

        // Avoid false positives on regex tokens like "entries:\s+" or "binding:\d+" where \s/\d/\w is not followed by a path letter.
        if (sep == '\\' && (ch == 's' || ch == 'd' || ch == 'w' || ch == 'S' || ch == 'D' || ch == 'W'))
        {
            return index + 1 < text.Length && (IsAsciiLetter(text[index + 1]) || text[index + 1] == '\\' || text[index + 1] == '/');
        }

        return true;
    }

    private static bool IsPathStartChar(char ch) =>
        IsAsciiLetter(ch) || (ch >= '0' && ch <= '9') || ch == '_' || ch == '.';

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsWordChar(char c) => IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '_' || c == ':';

    private static bool StartsWithOrdinal(string text, int index, string prefix)
    {
        if (index + prefix.Length >= text.Length)
        {
            return false;
        }

        for (int j = 0; j < prefix.Length; j++)
        {
            if (text[index + j] != prefix[j])
            {
                return false;
            }
        }

        return IsPathStartChar(text[index + prefix.Length]);
    }

    private static string ExtractSnippet(string text, int start)
    {
        int end = start;
        while (end < text.Length && end - start < 48 && !char.IsWhiteSpace(text[end]) && text[end] != '"' && text[end] != '\'')
        {
            end++;
        }

        return text.Substring(start, end - start);
    }

    private static bool IsGeneratedFilePath(string filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        return filePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || filePath.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || filePath.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || filePath.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) >= 0
            || filePath.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
