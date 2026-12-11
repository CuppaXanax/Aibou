using Aibou.Rendering.Shaders.Graph;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in HLSL (SM 6.0) shaders compiled via DXC. PostProcess, UiOverlay, and SpriteBatch are authored in C# with
/// <c>[AibouShader]</c> and generated at build time; MainScene and Lighting are read from embedded <c>.hlsl</c> files:
/// 1. MainScene (4-cascade CSM PCF, Preetham SH9 + octahedral IBL + SH-L1 probe GI, 4-MRT, RSM, skinned shadows)
/// 2. Lighting (Preetham physical sky, GGX IBL octahedral strip bake, half-res GTAO, bilateral AO blur, indirect composite + debug views, RSM probe GI update)
/// 3. PostProcess (bindless HDR exposure + ACES / AgX / NPR graphic tone mapping + vignette + piecewise sRGB encode + debug bypass)
/// 4. UiOverlay (2D screen-space UI)
/// 5. SpriteBatch (2D batched sprites)
/// </summary>
public static class BuiltInShaders
{
    /// <summary>
    /// Logical shader source path for the built-in full-screen lighting HLSL pass.
    /// </summary>
    public const string LightingHlslPath = "Hlsl/Passes/Lighting.hlsl";

    /// <summary>
    /// Logical shader source path for the built-in post-processing HLSL pass.
    /// </summary>
    public const string PostProcessHlslPath = "Hlsl/Passes/PostProcess.hlsl";

    /// <summary>
    /// Logical shader source path for the built-in UI overlay HLSL pass.
    /// </summary>
    public const string UiOverlayHlslPath = "Hlsl/Passes/UiOverlay.hlsl";

    /// <summary>
    /// Logical shader source path for the built-in 2D sprite batch HLSL pass.
    /// </summary>
    public const string SpriteBatchHlslPath = "Hlsl/Passes/SpriteBatch.hlsl";

    private static readonly EmbeddedShaderSourceProvider Embedded = new();

    private static readonly Lazy<string> LazyMainSceneHlsl = new(() =>
    {
        var generated = new InMemoryShaderSourceProvider();
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl: false);
        generated.SetSource(surfacePath, ShaderGraphCompiler.Compile(BuiltInShaderGraphs.StandardPbr()).Hlsl);
        var provider = new CompositeShaderSourceProvider(generated, Embedded);
        var preprocessor = new ShaderPreprocessor(provider);
        var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath
        };
        return preprocessor.Preprocess("Hlsl/Passes/ForwardMain.hlsl", defines: null, virtualIncludes: virtualIncludes, emitLineDirectives: true);
    });

    /// <summary>
    /// Gets the lazily flattened HLSL source for the default forward main scene shader.
    /// </summary>
    public static string MainSceneHlsl => LazyMainSceneHlsl.Value;

    /// <summary>
    /// Gets the HLSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    public static string LightingHlsl => ReadEmbedded(LightingHlslPath);

    /// <summary>
    /// Gets the HLSL source for the bindless HDR post-processing pass.
    /// </summary>
    public static string PostProcessHlsl => BuiltIn.PostProcessShader.Hlsl;

    /// <summary>
    /// Gets the HLSL source for the immediate-mode 2D UI overlay pass.
    /// </summary>
    public static string UiOverlayHlsl => BuiltIn.UiOverlayShader.Hlsl;

    /// <summary>
    /// Gets the HLSL source for the 2D batched sprite pass.
    /// </summary>
    public static string SpriteBatchHlsl => BuiltIn.SpriteBatchShader.Hlsl;

    private static string ReadEmbedded(string logicalPath)
    {
        if (Embedded.TryReadSource(logicalPath, out string source))
        {
            return source;
        }

        throw new InvalidOperationException($"Embedded built-in shader '{logicalPath}' could not be loaded.");
    }
}
