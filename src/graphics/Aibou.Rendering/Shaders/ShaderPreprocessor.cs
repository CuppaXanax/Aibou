using System.Text;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// AOT-safe load-time shader preprocessor shared by HLSL and WGSL that flattens <c>#include</c> directives, evaluates conditional compilation blocks, and enforces <c>#pragma once</c>.
/// A virtual include mapped to an empty path is treated as an optional include that is intentionally omitted.
/// </summary>
public sealed class ShaderPreprocessor
{
    private readonly IShaderSourceProvider _provider;

    /// <summary>
    /// Initializes a new <see cref="ShaderPreprocessor"/> reading included sources from <paramref name="provider"/>.
    /// </summary>
    public ShaderPreprocessor(IShaderSourceProvider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    /// <summary>
    /// Flattens and preprocesses the shader at <paramref name="logicalPath"/> using the specified active defines and virtual include mappings.
    /// </summary>
    public string Preprocess(
        string logicalPath,
        IReadOnlySet<string>? defines = null,
        IReadOnlyDictionary<string, string>? virtualIncludes = null,
        bool emitLineDirectives = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        string normalized = EmbeddedShaderSourceProvider.NormalizePath(logicalPath);
        if (!_provider.TryReadSource(normalized, out string rootSource))
        {
            throw new FileNotFoundException($"Shader source '{normalized}' was not found.", normalized);
        }

        return PreprocessCore(normalized, rootSource, defines, virtualIncludes, emitLineDirectives, dependencies: null);
    }

    /// <summary>
    /// Flattens and preprocesses an already-loaded shader source string.
    /// </summary>
    public string PreprocessSource(
        string logicalPath,
        string source,
        IReadOnlySet<string>? defines = null,
        IReadOnlyDictionary<string, string>? virtualIncludes = null,
        bool emitLineDirectives = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        ArgumentNullException.ThrowIfNull(source);

        return PreprocessCore(logicalPath, source, defines, virtualIncludes, emitLineDirectives, dependencies: null);
    }

    internal string PreprocessWithDependencies(
        string logicalPath,
        IReadOnlySet<string>? defines,
        IReadOnlyDictionary<string, string>? virtualIncludes,
        bool emitLineDirectives,
        out IReadOnlyCollection<string> dependencies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        string normalized = EmbeddedShaderSourceProvider.NormalizePath(logicalPath);
        if (!_provider.TryReadSource(normalized, out string rootSource))
        {
            throw new FileNotFoundException($"Shader source '{normalized}' was not found.", normalized);
        }

        var dependencySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string result = PreprocessCore(normalized, rootSource, defines, virtualIncludes, emitLineDirectives, dependencySet);
        dependencies = dependencySet;
        return result;
    }

    private string PreprocessCore(
        string logicalPath,
        string source,
        IReadOnlySet<string>? defines,
        IReadOnlyDictionary<string, string>? virtualIncludes,
        bool emitLineDirectives,
        HashSet<string>? dependencies)
    {
        var activeDefines = new HashSet<string>(StringComparer.Ordinal);
        if (defines is not null)
        {
            foreach (string d in defines)
            {
                if (!string.IsNullOrWhiteSpace(d))
                {
                    activeDefines.Add(d.Trim());
                }
            }
        }

        var pragmaOnceSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var includeStack = new List<string>(16);
        var output = new StringBuilder(source.Length * 2);

        ProcessFile(
            EmbeddedShaderSourceProvider.NormalizePath(logicalPath),
            source,
            activeDefines,
            virtualIncludes,
            pragmaOnceSeen,
            includeStack,
            emitLineDirectives,
            output,
            dependencies);

        return output.ToString();
    }

    private void ProcessFile(
        string currentPath,
        string source,
        HashSet<string> activeDefines,
        IReadOnlyDictionary<string, string>? virtualIncludes,
        HashSet<string> pragmaOnceSeen,
        List<string> includeStack,
        bool emitLineDirectives,
        StringBuilder output,
        HashSet<string>? dependencies)
    {
        if (pragmaOnceSeen.Contains(currentPath))
        {
            return;
        }

        for (int i = 0; i < includeStack.Count; i++)
        {
            if (string.Equals(includeStack[i], currentPath, StringComparison.OrdinalIgnoreCase))
            {
                string cycle = string.Join(" -> ", includeStack.Skip(i).Append(currentPath));
                throw new InvalidOperationException($"Cyclic shader #include detected: {cycle}");
            }
        }

        includeStack.Add(currentPath);
        dependencies?.Add(currentPath);

        if (emitLineDirectives)
        {
            output.Append("#line 1 \"").Append(currentPath).AppendLine("\"");
        }

        var condStack = new Stack<ConditionFrame>();
        using var reader = new StringReader(source);
        int lineNumber = 0;
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            lineNumber++;
            ReadOnlySpan<char> trimmed = rawLine.AsSpan().Trim();
            bool isActive = condStack.Count == 0 || condStack.Peek().BranchActive;

            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                ReadOnlySpan<char> directive = trimmed[1..].TrimStart();

                if (StartsWithKeyword(directive, "ifdef", out ReadOnlySpan<char> ifdefArg))
                {
                    bool parentActive = isActive;
                    bool cond = parentActive && activeDefines.Contains(ExtractFirstToken(ifdefArg));
                    condStack.Push(new ConditionFrame(parentActive, cond, cond));
                    continue;
                }

                if (StartsWithKeyword(directive, "ifndef", out ReadOnlySpan<char> ifndefArg))
                {
                    bool parentActive = isActive;
                    bool cond = parentActive && !activeDefines.Contains(ExtractFirstToken(ifndefArg));
                    condStack.Push(new ConditionFrame(parentActive, cond, cond));
                    continue;
                }

                if (StartsWithKeyword(directive, "if", out ReadOnlySpan<char> ifArg))
                {
                    bool parentActive = isActive;
                    bool cond = parentActive && EvaluateCondition(ifArg, activeDefines);
                    condStack.Push(new ConditionFrame(parentActive, cond, cond));
                    continue;
                }

                if (StartsWithKeyword(directive, "elif", out ReadOnlySpan<char> elifArg))
                {
                    if (condStack.Count == 0)
                    {
                        throw new InvalidOperationException($"Unexpected #elif at {currentPath}:{lineNumber}.");
                    }

                    var top = condStack.Pop();
                    bool cond = top.ParentActive && !top.AnyBranchTaken && EvaluateCondition(elifArg, activeDefines);
                    condStack.Push(new ConditionFrame(top.ParentActive, cond, top.AnyBranchTaken || cond));
                    continue;
                }

                if (StartsWithKeyword(directive, "else", out _))
                {
                    if (condStack.Count == 0)
                    {
                        throw new InvalidOperationException($"Unexpected #else at {currentPath}:{lineNumber}.");
                    }

                    var top = condStack.Pop();
                    bool cond = top.ParentActive && !top.AnyBranchTaken;
                    condStack.Push(new ConditionFrame(top.ParentActive, cond, true));
                    continue;
                }

                if (StartsWithKeyword(directive, "endif", out _))
                {
                    if (condStack.Count == 0)
                    {
                        throw new InvalidOperationException($"Unexpected #endif at {currentPath}:{lineNumber}.");
                    }

                    condStack.Pop();
                    continue;
                }

                if (!isActive)
                {
                    continue;
                }

                if (StartsWithKeyword(directive, "pragma", out ReadOnlySpan<char> pragmaArg))
                {
                    if (ExtractFirstToken(pragmaArg).Equals("once", StringComparison.Ordinal))
                    {
                        pragmaOnceSeen.Add(currentPath);
                        continue;
                    }
                    // Preserve non-once pragmas only for HLSL.
                    if (emitLineDirectives)
                    {
                        output.AppendLine(rawLine);
                    }
                    continue;
                }

                if (StartsWithKeyword(directive, "define", out ReadOnlySpan<char> defineArg))
                {
                    string sym = ExtractFirstToken(defineArg);
                    if (!string.IsNullOrEmpty(sym))
                    {
                        activeDefines.Add(sym);
                    }
                    if (emitLineDirectives)
                    {
                        output.AppendLine(rawLine);
                    }
                    continue;
                }

                if (StartsWithKeyword(directive, "undef", out ReadOnlySpan<char> undefArg))
                {
                    string sym = ExtractFirstToken(undefArg);
                    if (!string.IsNullOrEmpty(sym))
                    {
                        activeDefines.Remove(sym);
                    }
                    if (emitLineDirectives)
                    {
                        output.AppendLine(rawLine);
                    }
                    continue;
                }

                if (StartsWithKeyword(directive, "include", out ReadOnlySpan<char> includeArg))
                {
                    string target = ParseIncludeTarget(includeArg, currentPath, lineNumber, out bool isAngle);
                    if (virtualIncludes is not null &&
                        virtualIncludes.TryGetValue(target, out string? optionalPath) &&
                        string.IsNullOrWhiteSpace(optionalPath))
                    {
                        continue;
                    }

                    string resolvedPath = ResolveIncludePath(target, isAngle, currentPath, virtualIncludes);
                    if (!_provider.TryReadSource(resolvedPath, out string includedSource))
                    {
                        throw new FileNotFoundException(
                            $"Included shader '{target}' (resolved to '{resolvedPath}') referenced from {currentPath}:{lineNumber} was not found.",
                            resolvedPath);
                    }

                    ProcessFile(
                        resolvedPath,
                        includedSource,
                        activeDefines,
                        virtualIncludes,
                        pragmaOnceSeen,
                        includeStack,
                        emitLineDirectives,
                        output,
                        dependencies);

                    if (emitLineDirectives)
                    {
                        output.Append("#line ").Append(lineNumber + 1).Append(" \"").Append(currentPath).AppendLine("\"");
                    }
                    continue;
                }
            }

            if (isActive)
            {
                output.AppendLine(rawLine);
            }
        }

        if (condStack.Count != 0)
        {
            throw new InvalidOperationException($"Unterminated #if/#ifdef directive in {currentPath}.");
        }

        includeStack.RemoveAt(includeStack.Count - 1);
    }

    private static bool StartsWithKeyword(ReadOnlySpan<char> directive, string keyword, out ReadOnlySpan<char> remainder)
    {
        if (!directive.StartsWith(keyword, StringComparison.Ordinal))
        {
            remainder = default;
            return false;
        }

        if (directive.Length == keyword.Length)
        {
            remainder = ReadOnlySpan<char>.Empty;
            return true;
        }

        char next = directive[keyword.Length];
        if (char.IsWhiteSpace(next) || next == '(' || next == '"' || next == '<')
        {
            remainder = directive[keyword.Length..].Trim();
            return true;
        }

        remainder = default;
        return false;
    }

    private static string ExtractFirstToken(ReadOnlySpan<char> span)
    {
        span = span.Trim();
        int len = 0;
        while (len < span.Length && (char.IsLetterOrDigit(span[len]) || span[len] == '_'))
        {
            len++;
        }
        return len > 0 ? span[..len].ToString() : string.Empty;
    }

    private static string ParseIncludeTarget(ReadOnlySpan<char> arg, string currentPath, int lineNumber, out bool isAngle)
    {
        arg = arg.Trim();
        if (arg.Length >= 2 && arg[0] == '"')
        {
            int relEnd = arg[1..].IndexOf('"');
            if (relEnd > 0)
            {
                isAngle = false;
                return arg.Slice(1, relEnd).ToString();
            }
        }
        if (arg.Length >= 2 && arg[0] == '<')
        {
            int relEnd = arg[1..].IndexOf('>');
            if (relEnd > 0)
            {
                isAngle = true;
                return arg.Slice(1, relEnd).ToString();
            }
        }
        throw new InvalidOperationException($"Malformed #include directive at {currentPath}:{lineNumber}.");
    }

    private string ResolveIncludePath(
        string target,
        bool isAngle,
        string currentPath,
        IReadOnlyDictionary<string, string>? virtualIncludes)
    {
        if (virtualIncludes is not null && virtualIncludes.TryGetValue(target, out string? mapped))
        {
            return EmbeddedShaderSourceProvider.NormalizePath(mapped);
        }

        if (!isAngle)
        {
            int lastSlash = currentPath.LastIndexOf('/', StringComparison.Ordinal);
            if (lastSlash >= 0)
            {
                string dir = currentPath[..(lastSlash + 1)];
                string combined = CollapseRelativePath(dir + target);
                if (_provider.TryReadSource(combined, out _))
                {
                    return combined;
                }
            }
        }

        return EmbeddedShaderSourceProvider.NormalizePath(target);
    }

    private static string CollapseRelativePath(string path)
    {
        string[] parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part == ".")
            {
                continue;
            }

            if (part == ".." && stack.Count > 0)
            {
                stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                stack.Add(part);
            }
        }
        return string.Join('/', stack);
    }

    private static bool EvaluateCondition(ReadOnlySpan<char> expr, HashSet<string> defines)
    {
        // Strip trailing single-line comments
        int commentIdx = expr.IndexOf("//", StringComparison.Ordinal);
        if (commentIdx >= 0)
        {
            expr = expr[..commentIdx];
        }

        expr = expr.Trim();
        int pos = 0;
        return ParseOr(expr, ref pos, defines);
    }

    private static bool ParseOr(ReadOnlySpan<char> expr, ref int pos, HashSet<string> defines)
    {
        bool left = ParseAnd(expr, ref pos, defines);
        while (true)
        {
            SkipSpaces(expr, ref pos);
            if (pos + 1 < expr.Length && expr[pos] == '|' && expr[pos + 1] == '|')
            {
                pos += 2;
                bool right = ParseAnd(expr, ref pos, defines);
                left = left || right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private static bool ParseAnd(ReadOnlySpan<char> expr, ref int pos, HashSet<string> defines)
    {
        bool left = ParseUnary(expr, ref pos, defines);
        while (true)
        {
            SkipSpaces(expr, ref pos);
            if (pos + 1 < expr.Length && expr[pos] == '&' && expr[pos + 1] == '&')
            {
                pos += 2;
                bool right = ParseUnary(expr, ref pos, defines);
                left = left && right;
            }
            else
            {
                break;
            }
        }
        return left;
    }

    private static bool ParseUnary(ReadOnlySpan<char> expr, ref int pos, HashSet<string> defines)
    {
        SkipSpaces(expr, ref pos);
        if (pos < expr.Length && expr[pos] == '!')
        {
            pos++;
            return !ParseUnary(expr, ref pos, defines);
        }

        if (pos < expr.Length && expr[pos] == '(')
        {
            pos++;
            bool inner = ParseOr(expr, ref pos, defines);
            SkipSpaces(expr, ref pos);
            if (pos < expr.Length && expr[pos] == ')')
            {
                pos++;
            }

            return inner;
        }

        if (expr[pos..].StartsWith("defined", StringComparison.Ordinal))
        {
            pos += "defined".Length;
            SkipSpaces(expr, ref pos);
            bool hasParen = pos < expr.Length && expr[pos] == '(';
            if (hasParen)
            {
                pos++;
            }

            SkipSpaces(expr, ref pos);
            int start = pos;
            while (pos < expr.Length && (char.IsLetterOrDigit(expr[pos]) || expr[pos] == '_'))
            {
                pos++;
            }

            string sym = expr[start..pos].ToString();
            if (hasParen)
            {
                SkipSpaces(expr, ref pos);
                if (pos < expr.Length && expr[pos] == ')')
                {
                    pos++;
                }
            }
            return defines.Contains(sym);
        }

        int tokStart = pos;
        while (pos < expr.Length && (char.IsLetterOrDigit(expr[pos]) || expr[pos] == '_'))
        {
            pos++;
        }

        if (pos == tokStart)
        {
            return false;
        }

        ReadOnlySpan<char> token = expr[tokStart..pos];
        if (int.TryParse(token, out int numeric))
        {
            return numeric != 0;
        }
        return defines.Contains(token.ToString());
    }

    private static void SkipSpaces(ReadOnlySpan<char> expr, ref int pos)
    {
        while (pos < expr.Length && char.IsWhiteSpace(expr[pos]))
        {
            pos++;
        }
    }

    private readonly struct ConditionFrame(bool parentActive, bool branchActive, bool anyBranchTaken)
    {
        public readonly bool ParentActive = parentActive;
        public readonly bool BranchActive = branchActive;
        public readonly bool AnyBranchTaken = anyBranchTaken;
    }
}
