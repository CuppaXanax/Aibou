using System.Text;
using System.Text.RegularExpressions;
using Aibou.Rhi;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Encodes validated WGSL shader source for execution without runtime shader-compiler dependencies.
/// </summary>
public sealed partial class PrecompiledWgslShaderCompiler : IShaderCompiler
{
    /// <summary>
    /// Returns UTF-8 bytes for the WGSL shader source in the request.
    /// </summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!LooksLikeWgsl(request.Source))
        {
            throw new ArgumentException("Shader source must contain a non-empty WGSL function or stage declaration.", nameof(request));
        }

        return new ShaderCompileResult(Encoding.UTF8.GetBytes(request.Source), request.Name, FromCache: false);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="source"/> is WGSL (has a WGSL stage attribute or <c>fn</c> declaration) rather than HLSL.
    /// </summary>
    internal static bool LooksLikeWgsl(string? source) =>
        !string.IsNullOrEmpty(source) && WgslPattern().IsMatch(source);

    [GeneratedRegex(@"@(vertex|fragment|compute)\b|(^|\n)\s*fn\s+\w+\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex WgslPattern();
}
