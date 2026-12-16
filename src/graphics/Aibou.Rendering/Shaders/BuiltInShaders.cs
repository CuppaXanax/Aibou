using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders.Generated;
using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Built-in scene, lighting, and 2D shaders. Every built-in shader is authored in C# with <c>[AibouShader]</c> /
/// <c>[ShaderModule]</c> and generated to HLSL (SM 6.0) and WGSL at build time:
/// 1. MainScene (4-cascade CSM PCF, Preetham SH9 + octahedral IBL + SH-L1 probe GI, 4-MRT, RSM, skinned shadows)
/// 2. Lighting (Preetham physical sky, GGX IBL octahedral strip bake, half-res GTAO, bilateral AO blur, indirect composite + debug views, RSM probe GI update)
/// 3. PostProcess (bindless HDR exposure + ACES / AgX / NPR graphic tone mapping + vignette + piecewise sRGB encode + debug bypass)
/// 4. UiOverlay (2D screen-space UI)
/// 5. SpriteBatch (2D batched sprites)
/// </summary>
public static class BuiltInShaders
{
    /// <summary>
    /// Selects the shader source expected by the active graphics backend.
    /// </summary>
    /// <param name="device">The active graphics device.</param>
    /// <param name="hlsl">The HLSL shader source.</param>
    /// <param name="wgsl">The WGSL shader source.</param>
    /// <returns>The source for the active graphics device.</returns>
    public static string SelectSource(IRhiDevice device, string hlsl, string wgsl) =>
        device.ShaderTarget.IsWgsl ? wgsl : hlsl;

    /// <summary>Selects a source while evaluating only the active target's value.</summary>
    public static string SelectSource(IRhiDevice device, string hlsl, Func<string> wgsl) =>
        device.ShaderTarget.IsWgsl ? wgsl() : hlsl;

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

    /// <summary>Creates host-local flattened sources for the built-in graph-backed passes.</summary>
    public static BuiltInShaderSources CreateSources(IShaderGraphEmitter emitter) => new(emitter);
}
