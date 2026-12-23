using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Shaders.Generated;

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
    /// <summary>Gets the build-time fingerprint of renderer contracts, includes and generated artifacts.</summary>
    public static string DependencyFingerprint => GeneratedShaderRegistry.DependencyFingerprint;

    /// <summary>Looks up a standalone renderer module by shader name, without choosing a backend.</summary>
    public static GeneratedShaderModule? FindModule(string name) =>
        GeneratedShaderRegistry.TryGetModule(name, out var module) ? module : null;

    /// <summary>Gets the full-screen lighting module.</summary>
    public static GeneratedShaderModule Lighting => Passes.LightingShader.Module;

    /// <summary>Typed compositions for the multi-entry full-screen lighting shader.</summary>
    internal static class LightingPrograms
    {
        /// <summary>The Preetham sky graphics program.</summary>
        public static ShaderProgramReference Sky => Passes.LightingShader.Programs.Sky;
        /// <summary>The IBL bake graphics program.</summary>
        public static ShaderProgramReference IblBake => Passes.LightingShader.Programs.IblBake;
        /// <summary>The GTAO graphics program.</summary>
        public static ShaderProgramReference Gtao => Passes.LightingShader.Programs.Gtao;
        /// <summary>The AO blur graphics program.</summary>
        public static ShaderProgramReference AoBlur => Passes.LightingShader.Programs.AoBlur;
        /// <summary>The indirect composite graphics program.</summary>
        public static ShaderProgramReference Composite => Passes.LightingShader.Programs.Composite;
        /// <summary>The probe GI update graphics program.</summary>
        public static ShaderProgramReference GiUpdate => Passes.LightingShader.Programs.GiUpdate;
    }

    /// <summary>Gets the post-processing module.</summary>
    public static GeneratedShaderModule PostProcess => BuiltIn.PostProcessShader.Module;

    /// <summary>Gets the UI overlay module.</summary>
    public static GeneratedShaderModule UiOverlay => BuiltIn.UiOverlayShader.Module;

    /// <summary>Gets the sprite module.</summary>
    public static GeneratedShaderModule SpriteBatch => BuiltIn.SpriteBatchShader.Module;

    /// <summary>Gets the integer upscaling module.</summary>
    public static GeneratedShaderModule IntegerUpscale => BuiltIn.IntegerUpscaleShader.Module;

    /// <summary>
    /// Selects the shader source expected by the active graphics backend.
    /// </summary>
    /// <param name="device">The active graphics device.</param>
    /// <param name="hlsl">The HLSL shader source.</param>
    /// <param name="wgsl">The WGSL shader source.</param>
    /// <returns>The source for the active graphics device.</returns>
    internal static string SelectSource(IRhiDevice device, string hlsl, string wgsl) =>
        device.ShaderTarget.IsWgsl ? wgsl : hlsl;

    /// <summary>Selects a source while evaluating only the active target's value.</summary>
    internal static string SelectSource(IRhiDevice device, string hlsl, Func<string> wgsl) =>
        device.ShaderTarget.IsWgsl ? wgsl() : hlsl;

    internal static string ResolvePath(string logicalPath, RhiShaderTarget target) =>
        ShaderSourcePathResolver.Resolve(logicalPath, target);

    internal static string ResolveSource(
        string logicalPath,
        RhiShaderTarget target,
        string hlsl,
        string wgsl,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        string path = ResolvePath(logicalPath, target);
        if (overrides is not null && overrides.TryReadSource(path, out string overrideSource))
        {
            return overrideSource;
        }

        if (fallback is not null && fallback.TryReadSource(path, out string fallbackSource))
        {
            return fallbackSource;
        }

        return target.IsWgsl ? wgsl : hlsl;
    }

    /// <summary>
    /// Language-neutral shader source path for the built-in full-screen lighting pass.
    /// </summary>
    public const string LightingLogicalPath = "Passes/Lighting";

    /// <summary>
    /// Language-neutral shader source path for the built-in post-processing pass.
    /// </summary>
    public const string PostProcessLogicalPath = "Passes/PostProcess";

    /// <summary>
    /// Language-neutral shader source path for the built-in UI overlay pass.
    /// </summary>
    public const string UiOverlayLogicalPath = "Passes/UiOverlay";

    /// <summary>
    /// Language-neutral shader source path for the built-in 2D sprite batch pass.
    /// </summary>
    public const string SpriteBatchLogicalPath = "Passes/SpriteBatch";

    /// <summary>
    /// Language-neutral shader source path for the built-in integer upscale pass.
    /// </summary>
    public const string IntegerUpscaleLogicalPath = "Passes/IntegerUpscale";

    /// <summary>
    /// Gets the HLSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    internal static string LightingHlsl => Passes.LightingShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for full-screen lighting, sky, IBL, GTAO, and probe GI passes.
    /// </summary>
    internal static string LightingWgsl => Passes.LightingShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the bindless HDR post-processing pass.
    /// </summary>
    internal static string PostProcessHlsl => BuiltIn.PostProcessShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the post-processing pass.
    /// </summary>
    internal static string PostProcessWgsl => BuiltIn.PostProcessShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the immediate-mode 2D UI overlay pass.
    /// </summary>
    internal static string UiOverlayHlsl => BuiltIn.UiOverlayShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the UI overlay pass.
    /// </summary>
    internal static string UiOverlayWgsl => BuiltIn.UiOverlayShader.Wgsl;

    /// <summary>
    /// Gets the HLSL source for the 2D batched sprite pass.
    /// </summary>
    internal static string SpriteBatchHlsl => BuiltIn.SpriteBatchShader.Hlsl;

    /// <summary>
    /// Gets the WGSL source for the sprite batch pass.
    /// </summary>
    internal static string SpriteBatchWgsl => BuiltIn.SpriteBatchShader.Wgsl;

    /// <summary>Creates host-local flattened sources for the built-in graph-backed passes.</summary>
    public static BuiltInShaderSources CreateSources(IShaderGraphEmitter emitter) => new(emitter);
}
