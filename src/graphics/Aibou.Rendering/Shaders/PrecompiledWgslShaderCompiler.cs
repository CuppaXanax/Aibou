using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Resolves precompiled embedded WGSL shader modules by <see cref="ShaderCompileRequest.Name"/> for WebGPU execution without runtime shader-compiler dependencies.
/// </summary>
public sealed class PrecompiledWgslShaderCompiler : IShaderCompiler
{
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns UTF-8 WGSL module bytes for the requested built-in shader name.
    /// </summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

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
        "AibouPostVS" or "AibouPostPS" or "AibouPost" =>
            "Aibou.Rendering.Shaders.Generated.AibouPost.wgsl",
        "AibouUiVS" or "AibouUiPS" or "AibouUi" =>
            "Aibou.Rendering.Shaders.Generated.AibouUi.wgsl",
        "AibouSpriteVS" or "AibouSpritePS" or "AibouSprite" =>
            "Aibou.Rendering.Shaders.Generated.AibouSprite.wgsl",
        _ => $"Aibou.Rendering.Shaders.Generated.{requestName}.wgsl"
    };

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
