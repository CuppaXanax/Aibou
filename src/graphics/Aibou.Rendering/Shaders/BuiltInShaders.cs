using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Generated;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in scene, lighting, and 2D shaders. Every built-in shader is authored in C# with <c>[AibouShader]</c> /
/// <c>[ShaderModule]</c> and generated to HLSL (SM 6.0, compiled via DXC) and WGSL at build time:
/// 1. MainScene (4-cascade CSM PCF, Preetham SH9 + octahedral IBL + SH-L1 probe GI, 4-MRT, RSM, skinned shadows)
/// 2. Lighting (Preetham physical sky, GGX IBL octahedral strip bake, half-res GTAO, bilateral AO blur, indirect composite + debug views, RSM probe GI update)
/// 3. PostProcess (bindless HDR exposure + ACES / AgX / NPR graphic tone mapping + vignette + piecewise sRGB encode + debug bypass)
/// 4. UiOverlay (2D screen-space UI)
/// 5. SpriteBatch (2D batched sprites)
/// </summary>
public static class BuiltInShaders
{
    private static IShaderGraphEmitter? s_hlslEmitter;
    private static IShaderGraphEmitter? s_wgslEmitter;

    /// <summary>
    /// Configures the emitter used to compile built-in graph surfaces for the active backend.
    /// </summary>
    /// <param name="emitter">The active backend's graph emitter.</param>
    public static void ConfigureGraphEmitter(IShaderGraphEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        if (emitter.Language == ShaderTargetLanguage.Hlsl) s_hlslEmitter = emitter;
        else if (emitter.Language == ShaderTargetLanguage.Wgsl) s_wgslEmitter = emitter;
        else throw new ArgumentOutOfRangeException(nameof(emitter));
    }

    /// <summary>
    /// Selects the shader source expected by the active graphics backend.
    /// </summary>
    /// <param name="device">The active graphics device.</param>
    /// <param name="hlsl">The HLSL shader source.</param>
    /// <param name="wgsl">The WGSL shader source.</param>
    /// <returns>The source for the active graphics device.</returns>
    public static string SelectSource(IRhiDevice device, string hlsl, string wgsl) =>
        string.Equals(device.BackendName, "WebGPU", StringComparison.OrdinalIgnoreCase) ? wgsl : hlsl;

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

    /// <summary>
    /// Logical shader source path for the built-in integer upscale HLSL pass.
    /// </summary>
    public const string IntegerUpscaleHlslPath = "Hlsl/Passes/IntegerUpscale.hlsl";

    private static readonly Lazy<string> LazyMainSceneHlsl = new(() => FlattenStandardPass("Hlsl/Passes/ForwardMain.hlsl", wgsl: false));

    private static readonly Lazy<string> LazyMainSceneWgsl = new(() => FlattenStandardPass("Wgsl/Passes/ForwardMain.wgsl", wgsl: true));

    private static readonly Lazy<string> LazyShadowCasterWgsl = new(() => FlattenStandardPass("Wgsl/Passes/ShadowCaster.wgsl", wgsl: true));

    private static readonly Lazy<string> LazyRsmCasterWgsl = new(() => FlattenStandardPass("Wgsl/Passes/RsmCaster.wgsl", wgsl: true));

    /// <summary>
    /// Gets the lazily flattened HLSL source for the default forward main scene shader.
    /// </summary>
    public static string MainSceneHlsl => LazyMainSceneHlsl.Value;

    /// <summary>
    /// Gets the lazily flattened WGSL source for the default forward main scene shader (entry points <c>MainVS</c> and
    /// <c>MainPS</c>).
    /// </summary>
    public static string MainSceneWgsl => LazyMainSceneWgsl.Value;

    /// <summary>
    /// Gets the lazily flattened WGSL source for the default shadow caster shader (entry point <c>ShadowVS</c>).
    /// </summary>
    public static string ShadowCasterWgsl => LazyShadowCasterWgsl.Value;

    /// <summary>
    /// Gets the lazily flattened WGSL source for the default reflective shadow map caster shader (entry points
    /// <c>RsmVS</c> and <c>RsmPS</c>).
    /// </summary>
    public static string RsmCasterWgsl => LazyRsmCasterWgsl.Value;

    /// <summary>
    /// Gets the HLSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    public static string LightingHlsl => Passes.LightingShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    public static string LightingWgsl => Passes.LightingShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the bindless HDR post-processing pass.
    /// </summary>
    public static string PostProcessHlsl => BuiltIn.PostProcessShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the post-processing pass.
    /// </summary>
    public static string PostProcessWgsl => BuiltIn.PostProcessShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the immediate-mode 2D UI overlay pass.
    /// </summary>
    public static string UiOverlayHlsl => BuiltIn.UiOverlayShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the UI overlay pass.
    /// </summary>
    public static string UiOverlayWgsl => BuiltIn.UiOverlayShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the 2D batched sprite pass.
    /// </summary>
    public static string SpriteBatchHlsl => BuiltIn.SpriteBatchShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the sprite batch pass.
    /// </summary>
    public static string SpriteBatchWgsl => BuiltIn.SpriteBatchShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the nearest-neighbor integer upscale pass.
    /// </summary>
    public static string IntegerUpscaleHlsl => BuiltIn.IntegerUpscaleShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the integer upscale pass.
    /// </summary>
    public static string IntegerUpscaleWgsl => BuiltIn.IntegerUpscaleShader.Wgsl;

    private static string FlattenStandardPass(string passPath, bool wgsl)
    {
        var surfaces = new InMemoryShaderSourceProvider();
        string surfacePath = ShaderLibrary.GetGeneratedSurfacePath(ShaderLibrary.StandardTemplateName, wgsl);
        IShaderGraphEmitter emitter = (wgsl ? s_wgslEmitter : s_hlslEmitter)
            ?? throw new InvalidOperationException("The active backend must configure its graph emitter before using built-in graph shaders.");
        ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(BuiltInShaderGraphs.StandardPbr(), emitter);
        surfaces.SetSource(surfacePath, wgsl ? compilation.Wgsl : compilation.Hlsl);
        var provider = new CompositeShaderSourceProvider(surfaces, new GeneratedShaderSourceProvider());
        var preprocessor = new ShaderPreprocessor(provider);
        var virtualIncludes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AibouSurface"] = surfacePath
        };
        IReadOnlySet<string>? defines = wgsl ? new HashSet<string>(StringComparer.Ordinal) { "AIBOU_WEBGPU" } : null;
        return preprocessor.Preprocess(passPath, defines, virtualIncludes, emitLineDirectives: !wgsl);
    }
}