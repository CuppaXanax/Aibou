using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Aibou.Shaders;
using Aibou.Shaders.Generated;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Resolves WGSL shader modules for WebGPU execution without runtime shader-compiler dependencies: WGSL passed directly in
/// <see cref="ShaderCompileRequest.HlslSource"/> is used as-is; otherwise the module is resolved by <see cref="ShaderCompileRequest.Name"/>
/// from C# <c>[AibouShader]</c> generated modules, then from precompiled embedded WGSL resources.
/// </summary>
public sealed partial class PrecompiledWgslShaderCompiler : IShaderCompiler
{
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns UTF-8 WGSL module bytes for the requested built-in shader name.
    /// </summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (LooksLikeWgsl(request.HlslSource))
        {
            return new ShaderCompileResult(Encoding.UTF8.GetBytes(request.HlslSource), request.Name, FromCache: false);
        }

        if (TryGetGeneratedWgsl(request.Name, out string generated))
        {
            byte[] generatedBytes = Cache.GetOrAdd("generated:" + request.Name, _ => Encoding.UTF8.GetBytes(generated));
            return new ShaderCompileResult(generatedBytes, request.Name, FromCache: true);
        }

        string resourceName = ResolveResourceName(request.Name);
        byte[] bytes = Cache.GetOrAdd(resourceName, LoadEmbeddedResourceBytes);
        return new ShaderCompileResult(bytes, request.Name, FromCache: true);
    }

    /// <summary>
    /// Attempts to retrieve the UTF-8 WGSL source string for a shader name.
    /// </summary>
    public static bool TryGetWgslSource(string shaderName, out string wgslSource)
    {
        if (string.IsNullOrEmpty(shaderName))
        {
            wgslSource = string.Empty;
            return false;
        }

        if (TryGetGeneratedWgsl(shaderName, out wgslSource))
        {
            return true;
        }

        string resourceName = ResolveResourceName(shaderName);
        Assembly asm = typeof(PrecompiledWgslShaderCompiler).Assembly;
        using Stream? stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            wgslSource = string.Empty;
            return false;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        wgslSource = reader.ReadToEnd();
        return true;
    }

    private static string ResolveResourceName(string requestName) => requestName switch
    {
        "AibouMainVS" or "AibouMainPS" or "AibouShadowVS" or "AibouRsmVS" or "AibouRsmPS" or "AibouMain" =>
            "Aibou.Rendering.Shaders.Generated.AibouMain.wgsl",
        "AibouLightingVS" or "AibouSkyPS" or "AibouIblBakePS" or "AibouGtaoPS" or "AibouAoBlurPS" or "AibouCompositePS" or "AibouGiUpdatePS" or "AibouLighting" =>
            "Aibou.Rendering.Shaders.Generated.AibouLighting.wgsl",
        _ => $"Aibou.Rendering.Shaders.Generated.{requestName}.wgsl"
    };

    /// <summary>
    /// Resolves a request name such as <c>AibouUiVS</c> to the WGSL of the generated module <c>AibouUi</c> (or an exact module name match).
    /// </summary>
    private static bool TryGetGeneratedWgsl(string requestName, out string wgslSource)
    {
        if (TryGetModuleWgsl(requestName, out wgslSource))
        {
            return true;
        }

        if (requestName.Length > 2
            && (requestName.EndsWith("VS", StringComparison.Ordinal)
                || requestName.EndsWith("PS", StringComparison.Ordinal)
                || requestName.EndsWith("CS", StringComparison.Ordinal))
            && TryGetModuleWgsl(requestName[..^2], out wgslSource))
        {
            return true;
        }

        wgslSource = string.Empty;
        return false;
    }

    private static bool TryGetModuleWgsl(string moduleName, out string wgslSource)
    {
        if (GeneratedShaderRegistry.TryGetModule(moduleName, out GeneratedShaderModule? module) && module.Wgsl is { Length: > 0 } wgsl)
        {
            wgslSource = wgsl;
            return true;
        }

        wgslSource = string.Empty;
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="source"/> is WGSL (has a WGSL stage attribute or <c>fn</c> declaration) rather than HLSL.
    /// </summary>
    internal static bool LooksLikeWgsl(string? source) =>
        !string.IsNullOrEmpty(source) && WgslPattern().IsMatch(source);

    [GeneratedRegex(@"@(vertex|fragment|compute)\b|(^|\n)\s*fn\s+\w+\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex WgslPattern();

    private static byte[] LoadEmbeddedResourceBytes(string resourceName)
    {
        Assembly asm = typeof(PrecompiledWgslShaderCompiler).Assembly;
        using Stream? stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException(
                $"Precompiled WGSL shader resource '{resourceName}' was not found in assembly '{asm.GetName().Name}'.");
        }

        using var ms = new MemoryStream((int)stream.Length);
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
