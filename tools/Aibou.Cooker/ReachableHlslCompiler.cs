using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Aibou.RHI;

namespace Aibou.Cooker;

/// <summary>
/// Removes functions an entry point can't reach before compiling HLSL. Most permutations differ only in such functions,
/// so they become the same request and compile once. DXC drops unreachable functions anyway, so the bytes don't change.
/// </summary>
internal sealed class ReachableHlslCompiler(IShaderCompiler inner) : IShaderCompiler
{
    private static readonly FrozenSet<string> BlocksEndingInSemicolon =
        new[] { "struct", "class", "enum", "interface" }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> BufferBlocks =
        new[] { "cbuffer", "tbuffer" }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly SearchValues<char> Words =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    private readonly ConcurrentDictionary<string, Lazy<ShaderCompileResult?>> _reduced = new(StringComparer.Ordinal);

    public ShaderCompileResult Compile(ShaderCompileRequest request) => Share(request, out _).Value;

    /// <summary>
    /// Gets the result without compiling yet. When <paramref name="isFirst"/> is false, another request is already
    /// responsible for the same shader, so there is nothing to do until the result is needed.
    /// </summary>
    public Lazy<ShaderCompileResult> Share(ShaderCompileRequest request, out bool isFirst)
    {
        ArgumentNullException.ThrowIfNull(request);
        ShaderCompileRequest reduced = Reduce(request);
        if (ReferenceEquals(reduced, request))
        {
            isFirst = true;
            return new(() => inner.Compile(request));
        }

        Lazy<ShaderCompileResult?> compile = new(() => TryCompile(reduced));
        Lazy<ShaderCompileResult?> shared = _reduced.GetOrAdd(Convert.ToHexString(Hash(reduced)), compile);
        isFirst = ReferenceEquals(shared, compile);

        // If the reduced source fails, the full one gives an error that matches the shader as it was written.
        return new(() => shared.Value ?? inner.Compile(request));
    }

    private ShaderCompileResult? TryCompile(ShaderCompileRequest reduced)
    {
        try
        {
            return inner.Compile(reduced);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Hashes everything that affects the compiled bytes, which leaves out the request's name.</summary>
    internal static byte[] Hash(ShaderCompileRequest request)
    {
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(request.Source);
            writer.Write(request.EntryPoint);
            writer.Write((int)request.Stage);
            writer.Write(request.TargetProfile);
            foreach ((string name, string value) in (request.Defines ?? new Dictionary<string, string>())
                     .OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                writer.Write(name);
                writer.Write(value ?? string.Empty);
            }
        }

        return SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length));
    }
    /// <summary>Returns the request itself when its source uses anything this doesn't fully understand.</summary>
    internal static ShaderCompileRequest Reduce(ShaderCompileRequest request)
    {
        // These words also select compiler options, wherever they appear.
        if (request.Source.Contains("RayQuery", StringComparison.Ordinal) ||
            request.Source.Contains("RaytracingAccelerationStructure", StringComparison.Ordinal) ||
            Preprocess(request) is not { } text ||
            SplitDeclarations(text) is not { } declarations)
        {
            return request;
        }

        ILookup<string, int> functions = Enumerable.Range(0, declarations.Count)
            .Where(index => declarations[index].Function is not null)
            .ToLookup(index => declarations[index].Function!, StringComparer.Ordinal);
        if (!functions.Contains(request.EntryPoint))
        {
            return request;
        }

        bool[] kept = new bool[declarations.Count];
        HashSet<string> names = new(StringComparer.Ordinal);
        Stack<int> pending = new(functions[request.EntryPoint]);
        for (int i = 0; i < declarations.Count; i++)
        {
            if (declarations[i].Function is null)
            {
                pending.Push(i);
            }
        }

        foreach (string value in request.Defines?.Values ?? [])
        {
            Reach(value ?? string.Empty);
        }

        while (pending.TryPop(out int index))
        {
            if (!kept[index])
            {
                kept[index] = true;
                Reach(text[declarations[index].Range]);
            }
        }

        StringBuilder source = new();
        for (int i = 0; i < declarations.Count; i++)
        {
            if (kept[i])
            {
                source.Append(text.AsSpan()[declarations[i].Range].Trim()).Append('\n');
            }
        }

        return request with
        {
            Source = source.ToString(),
            Defines = request.Defines?
                .Where(define => names.Contains(define.Key))
                .ToDictionary(static define => define.Key, static define => define.Value, StringComparer.Ordinal)
        };

        void Reach(string code)
        {
            for (int i = 0; i < code.Length;)
            {
                if (!IsWord(code[i]))
                {
                    i++;
                    continue;
                }

                int start = i;
                while (i < code.Length && IsWord(code[i]))
                {
                    i++;
                }

                string name = code[start..i];
                if (names.Add(name))
                {
                    foreach (int function in functions[name])
                    {
                        pending.Push(function);
                    }
                }
            }
        }
    }

    /// <summary>Removes comments and line numbers and applies simple conditionals. Returns null for anything more.</summary>
    private static string? Preprocess(ShaderCompileRequest request)
    {
        StringBuilder text = new(request.Source.Length);
        HashSet<string> defined = new(request.Defines?.Keys ?? [], StringComparer.Ordinal);
        HashSet<string> emptyDefines = new(StringComparer.Ordinal);
        Stack<bool> conditions = new();
        foreach (ReadOnlySpan<char> sourceLine in request.Source.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> line = sourceLine.Trim();
            if (line.StartsWith("#line ", StringComparison.Ordinal))
            {
                continue;
            }

            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line[..comment].TrimEnd();
            }

            if (TryReadName(line, "#ifdef ", out string name))
            {
                conditions.Push(defined.Contains(name));
                continue;
            }

            if (TryReadName(line, "#ifndef ", out name))
            {
                conditions.Push(!defined.Contains(name));
                continue;
            }

            if (line is "#endif" && conditions.Count != 0)
            {
                conditions.Pop();
                continue;
            }

            if (line.StartsWith("#", StringComparison.Ordinal) && !line.StartsWith("#define ", StringComparison.Ordinal))
            {
                return null;
            }

            if (conditions.Contains(false))
            {
                continue;
            }

            if (TryReadName(line, "#define ", out name))
            {
                defined.Add(name);
                emptyDefines.Add(name);
                continue;
            }

            if (line.ContainsAny("#'\\") || (line.Contains('"') && !IsNamedAttribute(line)) || line.Contains("/*", StringComparison.Ordinal))
            {
                return null;
            }

            if (!line.IsEmpty)
            {
                text.Append(line).Append('\n');
            }
        }

        string result = text.ToString();
        return conditions.Count == 0 && !UsesAny(result, emptyDefines) ? result : null;

        static bool TryReadName(ReadOnlySpan<char> line, string directive, out string name)
        {
            bool matches = line.StartsWith(directive, StringComparison.Ordinal) &&
                !line[directive.Length..].ContainsAnyExcept(Words);
            name = matches ? line[directive.Length..].ToString() : string.Empty;
            return matches;
        }
    }

    /// <summary>Matches attributes such as <c>[outputtopology("triangle")]</c>, the only strings shaders here need.</summary>
    private static bool IsNamedAttribute(ReadOnlySpan<char> line)
    {
        int open = line.IndexOf("(\"", StringComparison.Ordinal);
        return open > 1 && line[0] == '[' && line.EndsWith("\")]", StringComparison.Ordinal) && line.Length >= open + 5 &&
            !line[1..open].ContainsAnyExcept(Words) && !line[(open + 2)..^3].ContainsAnyExcept(Words);
    }

    /// <summary>A name defined as nothing disappears from the code that uses it, which the reduced source wouldn't repeat.</summary>
    private static bool UsesAny(string text, HashSet<string> names) =>
        names.Any(name => text.Contains(name, StringComparison.Ordinal));

    private static List<(Range Range, string? Function)>? SplitDeclarations(string text)
    {
        List<(Range, string?)> declarations = [];
        int start = 0;
        int depth = 0;
        string? firstWord = null;
        string? lastWord = null;
        string? calledName = null;
        bool hasInitializer = false;
        bool isFunction = false;
        bool isBuffer = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (IsWord(c))
            {
                int wordStart = i;
                while (i + 1 < text.Length && IsWord(text[i + 1]))
                {
                    i++;
                }

                if (depth == 0)
                {
                    lastWord = text[wordStart..(i + 1)];
                    firstWord ??= lastWord;
                }

                continue;
            }

            switch (c)
            {
                case '=' when depth == 0:
                    hasInitializer = true;
                    break;
                case '(' or '[':
                    if (c == '(' && depth == 0)
                    {
                        calledName ??= lastWord;
                    }

                    depth++;
                    break;
                case '{':
                    if (depth++ == 0 && !hasInitializer)
                    {
                        isBuffer = firstWord is not null && BufferBlocks.Contains(firstWord);
                        isFunction = !isBuffer && firstWord is not null && !BlocksEndingInSemicolon.Contains(firstWord);
                        if (isFunction && calledName is null)
                        {
                            return null;
                        }
                    }

                    break;
                case ')' or ']' or '}':
                    if (--depth < 0)
                    {
                        return null;
                    }

                    if (c == '}' && depth == 0 && (isFunction || isBuffer))
                    {
                        End(i + 1);
                    }

                    break;
                case ';' when depth == 0:
                    End(i + 1);
                    break;
            }
        }

        return depth == 0 && string.IsNullOrWhiteSpace(text[start..]) ? declarations : null;

        void End(int end)
        {
            declarations.Add((start..end, isFunction ? calledName : null));
            start = end;
            firstWord = lastWord = calledName = null;
            hasInitializer = isFunction = isBuffer = false;
        }
    }

    private static bool IsWord(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
