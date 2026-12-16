using System.Text.RegularExpressions;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Permanent guardrail: every engine and sample shader is authored in C# (<c>[AibouShader]</c> / <c>[ShaderModule]</c>), so
/// <c>src/</c>, <c>samples/</c>, <c>demos/</c>, and <c>benchmarks/</c> must contain no raw shader files or JavaScript shader
/// source. C# literal checks run through <c>AIBOU006</c> during compilation; raw shaders remain allowed only under <c>tests/</c>.
/// </summary>
public sealed partial class NoRawShadersGuardrailTests
{
    private static readonly string[] ScannedRoots = ["src", "samples", "demos", "tests/Aibou.Benchmarks"];

    private static readonly string[] BannedExtensions = [".hlsl", ".hlsli", ".wgsl", ".wgsli", ".glsl", ".slang", ".fx", ".metal"];

    [Fact]
    public void ScannedRoots_ContainNoRawShaderFiles()
    {
        string root = FindRepoRoot();
        List<string> offenders = EnumerateFiles(root)
            .Where(f => BannedExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => Relative(root, f))
            .ToList();

        Assert.True(offenders.Count == 0, "Raw shader files are banned in src/, samples/, demos/, and benchmarks/; author them in C# instead:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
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

        Assert.True(offenders.Count == 0, "Raw shader code is banned in src/, samples/, demos/, and benchmarks/ JavaScript:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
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
