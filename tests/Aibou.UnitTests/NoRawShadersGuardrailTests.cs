using System.Text.RegularExpressions;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Permanent guardrail: every engine and sample shader is authored in C# (<c>[AibouShader]</c> / <c>[ShaderModule]</c>), so
/// <c>src/</c>, <c>samples/</c>, and <c>benchmarks/</c> must contain no raw shader files, no raw shader code in C# string
/// literals, and no raw shader code in JavaScript. Raw shaders remain allowed only under <c>tests/</c>.
/// </summary>
public sealed partial class NoRawShadersGuardrailTests
{
    private static readonly string[] ScannedRoots = ["src", "samples", "demos", "tests/Aibou.Benchmarks"];

    private static readonly string[] BannedExtensions = [".hlsl", ".hlsli", ".wgsl", ".wgsli", ".glsl", ".slang", ".fx", ".metal"];

    /// <summary>
    /// The only C# sources allowed to contain raw shader entry-point syntax in string literals: the shader generator itself
    /// and the shader graph compiler, both of which emit HLSL/WGSL text.
    /// </summary>
    private static readonly string[] ExemptCSharpPaths =
    [
        "tools/Aibou.Shaders.Generator/",
        "src/graphics/Aibou.Rhi/Shaders/Graph/ShaderGraphCompiler.cs",
    ];

    [Fact]
    public void ScannedRoots_ContainNoRawShaderFiles()
    {
        string root = FindRepoRoot();
        List<string> offenders = EnumerateFiles(root)
            .Where(f => BannedExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => Relative(root, f))
            .ToList();

        Assert.True(offenders.Count == 0, "Raw shader files are banned in src/, samples/, and benchmarks/; author them in C# instead:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void ScannedRoots_CSharpStringLiterals_ContainNoRawShaderCode()
    {
        string root = FindRepoRoot();
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string file in EnumerateFiles(root).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            string relative = Relative(root, file);
            if (IsExempt(relative))
            {
                continue;
            }

            scanned++;
            SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
            foreach (SyntaxToken token in tree.GetRoot().DescendantTokens(descendIntoTrivia: false))
            {
                if (IsStringLiteralToken(token) && SemanticAuditAnalyzer.ContainsRawShaderLiteral(token.ValueText))
                {
                    int line = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    offenders.Add($"{relative}({line}): {Truncate(token.Text)}");
                }
            }
        }

        Assert.True(scanned > 0, "No C# sources were scanned; the repository root was not resolved correctly.");
        Assert.True(offenders.Count == 0, "Raw shader code is banned in src/, samples/, and benchmarks/ C# string literals; author it in C# with [AibouShader] instead:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void ScannedRoots_JavaScript_ContainsNoRawShaderCode()
    {
        string root = FindRepoRoot();
        var offenders = new List<string>();
        foreach (string file in EnumerateFiles(root).Where(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (RawShaderPattern().IsMatch(lines[i]))
                {
                    offenders.Add($"{Relative(root, file)}({i + 1}): {Truncate(lines[i].Trim())}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Raw shader code is banned in src/, samples/, and benchmarks/ JavaScript:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void ExemptList_IsMinimalAndPointsAtExistingSources()
    {
        Assert.Equal(
            ["tools/Aibou.Shaders.Generator/", "src/graphics/Aibou.Rhi/Shaders/Graph/ShaderGraphCompiler.cs"],
            ExemptCSharpPaths);

        string root = FindRepoRoot();
        foreach (string exempt in ExemptCSharpPaths)
        {
            string full = Path.Combine(root, exempt.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(exempt.EndsWith('/') ? Directory.Exists(full) : File.Exists(full), $"Exempt path '{exempt}' no longer exists; remove it from the exempt list.");
        }

        Assert.True(IsExempt("tools/Aibou.Shaders.Generator/FunctionEmitter.cs"));
        Assert.False(IsExempt("tools/Aibou.Shaders.GeneratorExtras/Foo.cs"));
        Assert.False(IsExempt("src/graphics/Aibou.Rendering/Shaders/Graph/ShaderGraph.cs"));
        Assert.False(IsExempt("samples/Aibou.Samples.ReferenceApp/Program.cs"));
        Assert.False(IsExempt("tests/Aibou.Benchmarks/Program.cs"));
    }

    [Fact]
    public void RawShaderPattern_DetectsHlslAndWgslEntryPoints()
    {
        Assert.Matches(RawShaderPattern(), "float4 main() : SV_Target { return 0; }");
        Assert.Matches(RawShaderPattern(), "[numthreads(64, 1, 1)]");
        Assert.Matches(RawShaderPattern(), "@fragment fn fs() -> @location(0) vec4<f32>");
        Assert.Matches(RawShaderPattern(), "@compute @workgroup_size(64)");
        Assert.DoesNotMatch(RawShaderPattern(), "@vertexBuffer");
        Assert.DoesNotMatch(RawShaderPattern(), "MainPS");
    }

    private static bool IsStringLiteralToken(SyntaxToken token) => token.Kind() is
        SyntaxKind.StringLiteralToken or
        SyntaxKind.Utf8StringLiteralToken or
        SyntaxKind.SingleLineRawStringLiteralToken or
        SyntaxKind.MultiLineRawStringLiteralToken or
        SyntaxKind.Utf8SingleLineRawStringLiteralToken or
        SyntaxKind.Utf8MultiLineRawStringLiteralToken or
        SyntaxKind.InterpolatedStringTextToken or
        SyntaxKind.CharacterLiteralToken;

    private static bool IsExempt(string relativePath)
    {
        foreach (string exempt in ExemptCSharpPaths)
        {
            if (exempt.EndsWith('/')
                ? relativePath.StartsWith(exempt, StringComparison.OrdinalIgnoreCase)
                : string.Equals(relativePath, exempt, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        foreach (string scanned in ScannedRoots)
        {
            string dir = Path.Combine(root, scanned);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                string relative = Relative(root, file);
                if (relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase) || relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string Truncate(string text)
    {
        string singleLine = text.ReplaceLineEndings(" ");
        return singleLine.Length <= 120 ? singleLine : singleLine[..120] + "...";
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "Aibou.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Could not locate the repository root (Aibou.slnx).");
    }

    [GeneratedRegex(@"SV_(Position|Target|DispatchThreadID|VertexID|GroupID)|\[numthreads|@(vertex|fragment|compute)\b|@workgroup_size", RegexOptions.CultureInvariant)]
    private static partial Regex RawShaderPattern();
}
