using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering;

/// <summary>
/// Configures initialization and runtime behavior of <see cref="RendererSubsystem"/>.
/// Feature flags (<see cref="EnableSky"/>, <see cref="EnableSsao"/>, <see cref="EnableProbeGi"/>) are read once during initialization and are not dynamically toggled at runtime.
/// </summary>
public sealed class RendererOptions
{
    /// <summary>Gets or sets the strategy.</summary>
    public RenderStrategy Strategy { get; set; } = RenderStrategy.Hybrid;
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; set; } = 1280;
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; set; } = 720;

    /// <summary>Optional low-resolution 3D render target width; zero uses the backbuffer width.</summary>
    public uint InternalWidth { get; set; }

    /// <summary>Optional low-resolution 3D render target height; zero uses the backbuffer height.</summary>
    public uint InternalHeight { get; set; }

    /// <summary>Gets whether both internal dimensions are smaller than the output dimensions.</summary>
    public bool UseInternalResolution => InternalWidth > 0 && InternalHeight > 0 &&
        InternalWidth < Width && InternalHeight < Height;

    /// <summary>Gets the active 3D rendering width.</summary>
    public uint RenderWidth => UseInternalResolution ? InternalWidth : Width;

    /// <summary>Gets the active 3D rendering height.</summary>
    public uint RenderHeight => UseInternalResolution ? InternalHeight : Height;

    /// <summary>
    /// Gets or sets the per-cascade shadow resolution in texels. The 2x2 cascade atlas has dimensions <c>2 * ShadowMapSize</c>.
    /// </summary>
    public uint ShadowMapSize { get; set; } = 1024;

    /// <summary>
    /// Gets or sets the maximum view-space shadow distance in world units.
    /// </summary>
    public float ShadowDistance { get; set; } = 50.0f;

    /// <summary>
    /// Gets or sets the logarithmic/linear practical split blend factor (0 = linear, 1 = logarithmic).
    /// </summary>
    public float CascadeSplitLambda { get; set; } = 0.75f;

    /// <summary>
    /// Gets or sets the upstream light-space caster extension distance behind each cascade frustum.
    /// </summary>
    public float ShadowCasterExtension { get; set; } = 50.0f;

    /// <summary>
    /// Gets or sets whether clustered forward local light culling is enabled for the main perspective view.
    /// </summary>
    public bool EnableClusteredLighting { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum view-space depth in world units covered by the light cluster grid.
    /// </summary>
    public float ClusterMaxDistance { get; set; } = 200.0f;

    /// <summary>
    /// Gets or sets the maximum number of shadow-casting spot lights rendered per frame, clamped to the range 0 to 16.
    /// </summary>
    public int MaxShadowedSpotLights { get; set; } = 4;

    /// <summary>
    /// Gets or sets the square resolution in texels of the 4x4 local spot-light shadow atlas.
    /// </summary>
    public uint LocalShadowAtlasSize { get; set; } = 2048;

    /// <summary>
    /// Gets or sets whether the physical Preetham sky and specular IBL passes are enabled. Read once during initialization.
    /// </summary>
    public bool EnableSky { get; set; } = true;

    /// <summary>
    /// Gets or sets whether half-resolution Ground Truth Ambient Occlusion is enabled. Read once during initialization.
    /// </summary>
    public bool EnableSsao { get; set; } = true;

    /// <summary>
    /// Gets or sets whether reflective shadow map probe global illumination is enabled. Read once during initialization.
    /// </summary>
    public bool EnableProbeGi { get; set; } = true;

    /// <summary>
    /// Enables the screen-space normal-depth outline pass by default.
    /// </summary>
    public bool EnableScreenSpaceOutlines { get; set; }

    /// <summary>Enables the opt-in edge-aware FXAA post-process; disabled for pixel-identical legacy output.</summary>
    public bool EnableFxaa { get; set; }

    /// <summary>Builds a linear scene-depth copy before opaque shading for depth-offset toon rims and shader graphs.</summary>
    public bool EnableDepthPrePass { get; set; }

    /// <summary>Enables the opt-in screen-space linear hair-depth mask for anime face shadows.</summary>
    public bool EnableHairShadow { get; set; }

    /// <summary>Enables the opt-in Karis-averaged HDR bloom pyramid.</summary>
    public bool EnableBloom { get; set; }

    /// <summary>Enables the opt-in RGB555 dither and temporal history-feedback retro pass.</summary>
    public bool EnableRetroPost { get; set; }

    /// <summary>
    /// Gets or sets the screen-space ink color.
    /// </summary>
    public Vector3 ScreenSpaceOutlineColor { get; set; } = Vector3.Zero;

    /// <summary>
    /// Gets or sets the normal discontinuity threshold.
    /// </summary>
    public float ScreenSpaceNormalThreshold { get; set; } = 0.4f;

    /// <summary>
    /// Gets or sets the view-depth discontinuity threshold.
    /// </summary>
    public float ScreenSpaceDepthThreshold { get; set; } = 0.5f;

    /// <summary>
    /// Gets or sets the square resolution of the reflective shadow map targets in texels.
    /// </summary>
    public uint RsmSize { get; set; } = 256;

    /// <summary>
    /// Gets or sets the number of frames between reflective shadow map and probe GI updates; <c>1</c> updates every frame, while higher values such as <c>4</c> time-slice indirect GI updates for dense crowds.
    /// </summary>
    public uint RsmUpdateInterval { get; set; } = 1;

    /// <summary>
    /// Gets or sets the active lighting diagnostic visualization mode.
    /// </summary>
    public LightingDebugView DebugView { get; set; } = LightingDebugView.None;

    /// <summary>Gets or sets the enable temporal jitter.</summary>
    public bool EnableTemporalJitter { get; set; } = true;
    /// <summary>Gets or sets the use default 3D passes.</summary>
    public bool UseDefault3DPasses { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the engine's built-in generated shader source provider and default surface templates are registered in <see cref="Shaders.ShaderLibrary"/>.
    /// </summary>
    public bool IncludeBuiltInShaders { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional clear color used by <see cref="Passes.BackBufferClearPass"/> when <see cref="UseDefault3DPasses"/> is <c>false</c>.
    /// </summary>
    public Aibou.Core.Math.Color4? ClearColor { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of per-frame draw slots statically provisioned across all passes.
    /// </summary>
    public int MaxDrawsPerFrame { get; set; } = 16384;

    /// <summary>
    /// Gets or sets the maximum number of scene instances statically provisioned in <see cref="RenderScene"/>.
    /// </summary>
    public int MaxSceneInstances { get; set; } = 8192;

    /// <summary>
    /// Enables or disables the physical sky, screen-space ambient occlusion, and probe global illumination passes together.
    /// </summary>
    /// <param name="enabled"><see langword="true"/> to enable the global illumination feature pack; otherwise <see langword="false"/>.</param>
    /// <returns>This <see cref="RendererOptions"/> instance for chaining.</returns>
    public RendererOptions UseGlobalIllumination(bool enabled = true)
    {
        EnableSky = enabled;
        EnableSsao = enabled;
        EnableProbeGi = enabled;
        return this;
    }

    /// <summary>
    /// Enables the stylized non-photorealistic rendering passes (depth pre-pass, screen-space hair shadows, and optional screen-space edge outlines).
    /// </summary>
    /// <param name="screenSpaceOutlines"><see langword="true"/> to also enable screen-space normal-depth edge outlines.</param>
    /// <returns>This <see cref="RendererOptions"/> instance for chaining.</returns>
    public RendererOptions UseStylizedNpr(bool screenSpaceOutlines = false)
    {
        EnableDepthPrePass = true;
        EnableHairShadow = true;
        EnableScreenSpaceOutlines = screenSpaceOutlines;
        return this;
    }

    /// <summary>
    /// Enables the retro rendering pipeline with optional low internal 3D resolution feeding integer upscaling and the retro post-process pass.
    /// </summary>
    /// <param name="internalWidth">Optional low-resolution 3D render target width; zero keeps the backbuffer width.</param>
    /// <param name="internalHeight">Optional low-resolution 3D render target height; zero keeps the backbuffer height.</param>
    /// <returns>This <see cref="RendererOptions"/> instance for chaining.</returns>
    public RendererOptions UseRetroPipeline(uint internalWidth = 320, uint internalHeight = 240)
    {
        InternalWidth = internalWidth;
        InternalHeight = internalHeight;
        EnableRetroPost = true;
        EnableFxaa = false;
        return this;
    }

    /// <summary>
    /// Configures the post-processing feature pack (HDR bloom and edge-aware FXAA).
    /// </summary>
    /// <param name="bloom"><see langword="true"/> to enable Karis-averaged HDR bloom.</param>
    /// <param name="fxaa"><see langword="true"/> to enable display-space FXAA.</param>
    /// <returns>This <see cref="RendererOptions"/> instance for chaining.</returns>
    public RendererOptions UsePostProcessing(bool bloom = true, bool fxaa = true)
    {
        EnableBloom = bloom;
        EnableFxaa = fxaa;
        return this;
    }
}
