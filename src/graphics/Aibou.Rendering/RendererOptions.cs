using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>
/// Configures initialization and runtime behavior of <see cref="RendererSubsystem"/>.
/// Feature flags (<see cref="EnableSky"/>, <see cref="EnableSsao"/>, <see cref="EnableProbeGi"/>) are read once during initialization and are not dynamically toggled at runtime.
/// Multisampling is opt-in through <see cref="MsaaSampleCount"/> and currently requires the compatible forward-only combination enforced by <see cref="Validate"/>.
/// </summary>
public sealed class RendererOptions
{
    private const int MobileMaxShadowedSpotLights = 2;
    private readonly List<Action<RenderPassRecipe>> _recipeConfigurators = [];
    private readonly List<IRendererFeature> _features = [];
    /// <summary>Gets the registered renderer features.</summary>
    public IReadOnlyList<IRendererFeature> Features => _features;

    /// <summary>Registers an optional renderer feature.</summary>
    public RendererOptions AddFeature(IRendererFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        if (!_features.Any(existing => ReferenceEquals(existing, feature)))
        {
            _features.Add(feature);
        }
        return this;
    }

    /// <summary>Chooses the lighting strategy. Forward masks hybrid lighting settings without clearing them.</summary>
    public RenderStrategy Strategy { get; set; } = RenderStrategy.Hybrid;
    /// <summary>Gets the optional capability-aware quality profile. The default preserves all existing settings.</summary>
    public RendererQualityPreset QualityPreset { get; private set; }
    /// <summary>Gets or sets an explicit resident GPU-memory budget for profile-driven automatic downgrades; zero uses the device estimate.</summary>
    public ulong GpuMemoryBudgetBytes { get; set; }
    /// <summary>Gets or sets an explicit estimated render-target bandwidth budget in bytes per second; zero uses the profile estimate.</summary>
    public ulong GpuBandwidthBudgetBytesPerSecond { get; set; }
    /// <summary>Optional upper bounds used to exercise lower-capability renderer paths without claiming unsupported device features.</summary>
    public RHIDeviceCapabilityLimits? CapabilityLimits { get; private set; }
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; set; } = 1280;
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; set; } = 720;

    /// <summary>Gets or sets the forward scene attachment sample count. One disables MSAA; supported values are 1, 2, 4, or 8.</summary>
    public uint MsaaSampleCount { get; set; } = 1;

    /// <summary>Gets or sets whether the renderer requests vertical synchronization at presentation; the backend may ignore the request.</summary>
    public bool VSync { get; set; } = true;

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

    /// <summary>Gets whether TAA temporally upscales internal resolution directly to full output dimensions.</summary>
    internal bool UseTemporalUpscaling => EnableTaa && UseInternalResolution && !EnableRetroPost;
    internal float QualityResolutionScaleCap { get; set; } = 1f;

    internal RendererOptions ForQualitySelection() =>
        QualityPreset == RendererQualityPreset.None && CapabilityLimits is null &&
        GpuMemoryBudgetBytes == 0 && GpuBandwidthBudgetBytesPerSecond == 0
            ? (RendererOptions)MemberwiseClone()
            : this;

    /// <summary>Gets the active post-TAA HDR/LDR pass width.</summary>
    internal uint PostWidth => UseTemporalUpscaling ? Width : RenderWidth;

    /// <summary>Gets the active post-TAA HDR/LDR pass height.</summary>
    internal uint PostHeight => UseTemporalUpscaling ? Height : RenderHeight;

    /// <summary>Gets whether display-space FXAA is scheduled; by default SMAA and TAA take precedence.</summary>
    internal bool UseFxaaPass => EnableFxaa && !EnableSmaa && (!EnableTaa || EnableFxaaAfterTaa);

    /// <summary>Gets whether the spatial SMAA edge, weight, and neighborhood passes are scheduled (TAA takes precedence).</summary>
    internal bool UseSmaaPass => EnableSmaa && !EnableTaa;

    /// <summary>Gets whether a spatial antialiasing pass requires an intermediate LDR target.</summary>
    internal bool UseSpatialAaPass => UseFxaaPass || UseSmaaPass;

    /// <summary>
    /// Gets or sets the positive maximum number of unique skinned bone palettes uploaded per frame (defaults to <c>1024</c>).
    /// </summary>
    public int MaxSkinnedPalettesPerFrame { get; set; } = BonePaletteAllocator.DefaultMaxSkinnedPalettesPerFrame;

    /// <summary>
    /// Matrix slots per current/previous bone buffer, including four-matrix alignment per palette.
    /// Zero derives 128 slots per palette. A pose that does not fit is skipped in full.
    /// </summary>
    public int MaxBoneMatricesPerFrame { get; set; }


    /// <summary>Gets or sets the maximum distance for hull outlines; zero disables distance culling.</summary>
    public float OutlineMaxDistance { get; set; }

    /// <summary>Gets or sets the maximum camera distance in world units for casting stylized hair shadows (<c>0</c> = unlimited).</summary>
    public float HairShadowMaxDistance { get; set; }

    /// <summary>Gets or sets the minimum projected screen-space bounding-sphere radius in pixels for opaque sub-meshes (<c>0</c> = unlimited).</summary>
    public float SmallFeatureMinScreenRadiusPx { get; set; }

    /// <summary>Gets or sets the minimum projected radius in pixels for transparent overlays; zero disables size culling.</summary>
    public float TransparentMinScreenRadiusPx { get; set; }

    /// <summary>
    /// Gets or sets whether the GPU compute skin cache runs once per frame before raster passes,
    /// skinning and morphing each animated mesh in compute so downstream shadow, depth, main, and RSM passes
    /// read pre-deformed vertices. Outlines evaluate their own smoothed hull normals from the source mesh.
    /// </summary>
    public bool EnableComputeSkinCache { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of pre-skinned vertices allocated per frame slot in the GPU compute skin cache.
    /// The scene capacity bounds the number of cached pairs. Meshes that do not fit use vertex shader skinning.
    /// </summary>
    public uint SkinCacheVertexCapacity { get; set; } = 262_144;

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
    /// A cluster exceeding the index list capacity falls back to evaluating all local lights.
    /// </summary>
    public bool EnableClusteredLighting { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum view-space depth in world units covered by the light cluster grid.
    /// </summary>
    public float ClusterMaxDistance { get; set; } = 200.0f;

    /// <summary>Maximum spot-light shadow maps selected per frame. The shared atlas slot budget applies across light types.</summary>
    public int MaxShadowedSpotLights { get; set; } = 4;

    /// <summary>Maximum point-light shadow cubes selected per frame. Each cube consumes six shared atlas slots.</summary>
    public int MaxShadowedPointLights { get; set; }

    /// <summary>Maximum shadow-casting area emitters selected per frame. Each quadrature sample consumes a slot (two for two-sided emitters).</summary>
    public int MaxShadowedAreaLights { get; set; }

    /// <summary>Maximum number of local shadow-map tiles resident in the shared atlas. Tile resolution scales with the square atlas grid.</summary>
    public int LocalShadowSlotBudget { get; set; } = ClusterMath.MaxLocalShadowSlots;

    /// <summary>Gets or sets the square resolution in texels of the shared local-light shadow atlas.</summary>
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

    /// <summary>Allows enabled FXAA to smooth display edges after TAA and tone mapping, outside temporal history.</summary>
    public bool EnableFxaaAfterTaa { get; set; }

    /// <summary>Enables opt-in single-pass subpixel morphological antialiasing; TAA takes precedence.</summary>
    public bool EnableSmaa { get; set; }

    /// <summary>Builds a linear scene-depth copy before opaque shading for depth-offset toon rims and shader graphs.</summary>
    public bool EnableDepthPrePass { get; set; }
    /// <summary>Forces GPU occlusion culling on or off with a depth prepass. Null selects dense instanced scenes automatically.</summary>
    public bool? EnableGpuSceneVisibility { get; set; }
    internal bool ForceDepthOnlyBaselineForTests { get; set; }
    /// <summary>Reads back GPU visibility survivor counts for diagnostics; adds a small per-frame copy when enabled.</summary>
    public bool EnableGpuSceneVisibilityReadback { get; set; }

    /// <summary>Enables the opt-in screen-space linear hair-depth mask for anime face shadows.</summary>
    public bool EnableHairShadow { get; set; }

    /// <summary>Enables the opt-in Karis-averaged HDR bloom pyramid.</summary>
    public bool EnableBloom { get; set; }

    /// <summary>Enables the opt-in RGB555 dither and temporal history-feedback retro pass.</summary>
    public bool EnableRetroPost { get; set; }

    /// <summary>Enables opt-in HDR temporal anti-aliasing and temporal upscaling.</summary>
    public bool EnableTaa { get; set; }

    /// <summary>Optional supported vendor reconstruction pass; falls back to built-in TAA when unsupported.</summary>
    public PostProcess.IPostProcessReconstructionExtension? ReconstructionExtension { get; set; }

    /// <summary>Gets or sets the temporal history blend weight for TAA (clamped to <c>[0, 0.97]</c>).</summary>
    public float TaaHistoryWeight { get; set; } = 0.9f;

    /// <summary>Gets or sets the subtle contrast-adaptive sharpening strength applied after TAA resolve.</summary>
    public float TaaSharpening { get; set; } = 0.15f;

    /// <summary>Enables opt-in HDR screen-space reflections before TAA, depth of field, and bloom.</summary>
    public bool EnableSsr { get => Strategy != RenderStrategy.Forward && field; set; }

    /// <summary>Gets or sets the screen-space reflection blend intensity.</summary>
    public float SsrIntensity { get; set; } = 0.6f;

    /// <summary>Gets or sets the maximum screen-space reflection raymarch distance in world units.</summary>
    public float SsrMaxDistance { get; set; } = 32f;

    /// <summary>Gets or sets the screen-space reflection depth thickness threshold in world units.</summary>
    public float SsrThickness { get; set; } = 0.25f;

    /// <summary>Enables opt-in inline hardware ray-traced directional shadows when supported by the graphics device.</summary>
    public bool EnableRayTracedShadows { get => Strategy != RenderStrategy.Forward && field; set; }

    /// <summary>Enables opt-in inline hardware ray-traced reflections when supported by the graphics device.</summary>
    public bool EnableRayTracedReflections { get => Strategy != RenderStrategy.Forward && field; set; }

    /// <summary>Use a single screen/ray/probe resolve instead of standalone SSR or RT reflections.</summary>
    public bool EnableHybridReflections { get => Strategy != RenderStrategy.Forward && field; set; }

    /// <summary>Permit inline ray queries on capable devices for uncertain screen hits.</summary>
    public bool HybridReflectionRayQueries { get; set; } = true;

    /// <summary>Includes the standalone hardware ray query program when cooking hardware-capable tiers.</summary>
    public bool EnableRayQueries { get; set; }

    /// <summary>Includes the reference path tracing compute program on hardware ray-query tiers.</summary>
    public bool EnablePathTracing { get; set; }

    /// <summary>Enables the desktop HDR resolve for views with an attached dynamic lighting renderer.</summary>
    public bool EnableDynamicLighting { get => Strategy != RenderStrategy.Forward && field; set; }

    /// <summary>Optional raster-primary wavefront transport budget; null keeps the reference transport.</summary>
    public Dynamic.HybridLightingBudget? HybridLighting { get; set; }

    internal bool ForceDynamicLightingComputeTraversalForTests { get; set; }

    /// <summary>Includes the desktop physical sky and volume pass. Activate with RenderScene.Atmosphere.Enabled.</summary>
    public bool EnableAtmosphere { get; set; }

    /// <summary>Gets or sets the surface normal and minimum-distance bias in world units for hardware shadow rays.</summary>
    public float RtShadowBias { get; set; } = 0.02f;

    /// <summary>Gets or sets the maximum trace distance in world units for hardware shadow and reflection rays.</summary>
    public float RtShadowMaxDistance { get; set; } = 128f;

    /// <summary>Gets or sets the Fresnel blend intensity for hardware ray-traced reflections.</summary>
    public float RtReflectionIntensity { get; set; } = 0.5f;

    /// <summary>Enables opt-in per-object directional motion blur in HDR.</summary>
    public bool EnableMotionBlur { get; set; }

    /// <summary>Gets or sets the motion blur velocity scale multiplier.</summary>
    public float MotionBlurIntensity { get; set; } = 0.5f;

    /// <summary>Gets or sets the maximum motion blur sample radius in UV units.</summary>
    public float MotionBlurMaxVelocity { get; set; } = 0.05f;

    /// <summary>Enables opt-in thin-lens HDR bokeh depth of field.</summary>
    public bool EnableDepthOfField { get; set; }

    /// <summary>Gets or sets the depth-of-field focus plane distance in world units.</summary>
    public float DofFocusDistance { get; set; } = 10f;

    /// <summary>Gets or sets the depth-of-field focal range half-width in world units.</summary>
    public float DofFocalRange { get; set; } = 6f;

    /// <summary>Gets or sets the maximum depth-of-field bokeh disk radius in pixels.</summary>
    public float DofMaxBlurRadius { get; set; } = 8f;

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
    /// Gets or sets the back-buffer clear color for custom passes, or the linear HDR background
    /// before tone mapping for standard 3D rendering with the sky disabled.
    /// </summary>
    public Aibou.Core.Math.Color4? ClearColor { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of per-frame draw slots statically provisioned across all passes.
    /// </summary>
    public int MaxDrawsPerFrame { get; set; } = 16384;

    /// <summary>
    /// Gets or sets the maximum number of content GPU upload tickets drained by the renderer per frame.
    /// A value of zero disables renderer-driven content uploads.
    /// </summary>
    public int MaxContentUploadsPerFrame { get; set; } = 4;

    /// <summary>Gets or sets whether meshes missing from the GPU cache upload immediately during drawing or wait for the queued content-upload drain.</summary>
    public MeshFirstUsePolicy MeshFirstUse { get; set; } = MeshFirstUsePolicy.Immediate;

    /// <summary>Soft byte limit for queued mesh uploads. Zero disables the limit; the first mesh always makes progress.</summary>
    public long MaxContentUploadBytesPerFrame { get; set; }

    /// <summary>Soft elapsed time limit for queued mesh uploads. Zero disables the limit. In-progress uploads are never interrupted.</summary>
    public TimeSpan ContentUploadTimeBudget { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of scene instances statically provisioned in <see cref="RenderScene"/>.
    /// </summary>
    public int MaxSceneInstances { get; set; } = RenderScene.DefaultMaxInstances;

    /// <summary>Registers a mutation applied to the default 3D pass recipe during renderer initialization.</summary>
    public RendererOptions ConfigureDefault3DRecipe(Action<RenderPassRecipe> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _recipeConfigurators.Add(configure);
        return this;
    }

    internal void ApplyDefault3DRecipe(RenderPassRecipe recipe)
    {
        try
        {
            foreach (Action<RenderPassRecipe> configure in _recipeConfigurators)
            {
                configure(recipe);
            }
        }
        catch
        {
            recipe.Dispose();
            throw;
        }
    }

    /// <summary>Validates dimensions and resource capacities before renderer creation.</summary>
    public void Validate()
    {
        HybridLighting?.Validate(RenderWidth, RenderHeight);
        if (!Enum.IsDefined(Strategy))
        {
            throw new ArgumentOutOfRangeException(nameof(Strategy));
        }

        if (MsaaSampleCount is not (1 or 2 or 4 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(MsaaSampleCount), "MSAA sample count must be 1, 2, 4, or 8.");
        }

        if (MsaaSampleCount > 1)
        {
            if (!UseDefault3DPasses ||
                EnableDepthPrePass || EnableSsao || EnableProbeGi || EnableHairShadow ||
                EnableScreenSpaceOutlines || EnableSsr || EnableTaa || EnableDepthOfField ||
                EnableMotionBlur || EnableRayTracedShadows || EnableRayTracedReflections || EnableHybridReflections ||
                EnableDynamicLighting || EnableAtmosphere || EnablePathTracing || EnableRayQueries)
            {
                throw new ArgumentException(
                    "MSAA currently supports the forward scene path only; disable depth prepass, SSAO, probe GI, hair/screen-space outlines, SSR, temporal reconstruction, depth of field, motion blur, ray tracing, ray queries/path tracing, dynamic lighting, and atmosphere.");
            }
        }

        if (Width == 0 || Height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Width), "Output dimensions must be non-zero.");
        }

        if ((InternalWidth == 0) != (InternalHeight == 0))
        {
            throw new ArgumentException("InternalWidth and InternalHeight must both be zero or both be non-zero.");
        }

        if (InternalWidth >= Width && InternalWidth != 0 || InternalHeight >= Height && InternalHeight != 0)
        {
            throw new ArgumentException("Internal dimensions must be smaller than output dimensions.");
        }

        if (MaxContentUploadsPerFrame < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxContentUploadsPerFrame));
        }

        if (MaxContentUploadBytesPerFrame < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxContentUploadBytesPerFrame));
        }

        if (ContentUploadTimeBudget < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ContentUploadTimeBudget));
        }

        if (!Enum.IsDefined(MeshFirstUse))
        {
            throw new ArgumentOutOfRangeException(nameof(MeshFirstUse));
        }

        if (MeshFirstUse == MeshFirstUsePolicy.QueuedOnly &&
            (!UseDefault3DPasses || MaxContentUploadsPerFrame == 0))
        {
            throw new ArgumentException("Queued-only mesh first use requires the default 3D passes and an enabled content-upload drain.", nameof(MeshFirstUse));
        }

        if (!UseDefault3DPasses)
        {
            return;
        }

        if (MaxDrawsPerFrame <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxDrawsPerFrame));
        }

        RenderScene.ValidateCapacity(MaxSceneInstances, nameof(MaxSceneInstances));

        int paletteLimit = MaxBoneMatricesPerFrame == 0
            ? BonePaletteAllocator.MaxMatrixCapacity / BonePaletteAllocator.DefaultMatricesPerPalette
            : Array.MaxLength / BonePaletteAllocator.DirectSlotsPerPalette;
        if (MaxSkinnedPalettesPerFrame <= 0 || MaxSkinnedPalettesPerFrame > paletteLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxSkinnedPalettesPerFrame));
        }

        if (MaxBoneMatricesPerFrame < 0 || MaxBoneMatricesPerFrame > BonePaletteAllocator.MaxMatrixCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBoneMatricesPerFrame));
        }


        if (LocalShadowSlotBudget < 1 || LocalShadowSlotBudget > ClusterMath.MaxSupportedLocalShadowSlots)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalShadowSlotBudget));
        }

        if (MaxShadowedSpotLights < 0 || MaxShadowedSpotLights > ClusterMath.MaxSupportedLocalShadowSlots)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxShadowedSpotLights));
        }

        if (MaxShadowedPointLights < 0 || MaxShadowedPointLights > ClusterMath.MaxShadowedPointLights)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxShadowedPointLights));
        }

        if (MaxShadowedAreaLights < 0 || MaxShadowedAreaLights > RenderScene.MaxLocalLights)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxShadowedAreaLights));
        }

        if (SkinCacheVertexCapacity == 0 || SkinCacheVertexCapacity > Skinning.GpuSkinCache.MaxVertexCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(SkinCacheVertexCapacity));
        }

        if (ShadowMapSize == 0 || LocalShadowAtlasSize == 0 || RsmSize == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ShadowMapSize), "Shadow and RSM sizes must be non-zero.");
        }

        if (ShadowDistance <= 0 || ClusterMaxDistance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ShadowDistance));
        }

        if (TaaHistoryWeight < 0 || TaaHistoryWeight > 0.97f)
        {
            throw new ArgumentOutOfRangeException(nameof(TaaHistoryWeight));
        }

        if (CascadeSplitLambda < 0 || CascadeSplitLambda > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(CascadeSplitLambda));
        }

        if (RsmUpdateInterval == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(RsmUpdateInterval));
        }
    }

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

    /// <summary>
    /// Enables the full cinematic HDR post-processing suite (SSR, TAA, Bokeh Depth of Field, Per-Object Motion Blur, and Bloom)
    /// with balanced filmic defaults and FXAA disabled in favor of TAA.
    /// </summary>
    /// <returns>This <see cref="RendererOptions"/> instance for chaining.</returns>
    public RendererOptions UseCinematicPostPreset()
    {
        EnableSsr = true;
        SsrIntensity = 0.6f;
        SsrMaxDistance = 32f;
        SsrThickness = 0.25f;

        EnableTaa = true;
        TaaHistoryWeight = 0.9f;
        TaaSharpening = 0.15f;

        EnableDepthOfField = true;
        DofFocusDistance = 10f;
        DofFocalRange = 6f;
        DofMaxBlurRadius = 8f;

        EnableMotionBlur = true;
        MotionBlurIntensity = 0.5f;
        MotionBlurMaxVelocity = 0.05f;

        EnableBloom = true;
        EnableFxaa = false;
        return this;
    }

    /// <summary>
    /// Applies a mobile-friendly starting profile. Device support and the estimated GPU-memory budget further constrain it during renderer creation.
    /// </summary>
    public RendererOptions UseMobileQuality()
    {
        QualityPreset = RendererQualityPreset.Mobile;
        if (InternalWidth == 0 && Width > 1 && Height > 1)
        {
            InternalWidth = (uint)((ulong)Width * 4 / 5);
            InternalHeight = (uint)((ulong)Height * 4 / 5);
        }
        MsaaSampleCount = 1;
        ShadowMapSize = 512;
        LocalShadowAtlasSize = 1024;
        LocalShadowSlotBudget = 16;
        RsmSize = 128;
        MaxShadowedSpotLights = System.Math.Min(MaxShadowedSpotLights, MobileMaxShadowedSpotLights);
        EnableSky = true;
        EnableSsao = true;
        EnableProbeGi = false;
        EnableTaa = true;
        EnableBloom = true;
        EnableSsr = false;
        EnableHybridReflections = false;
        EnableRayTracedShadows = false;
        EnableRayTracedReflections = false;
        EnableDynamicLighting = false;
        EnableAtmosphere = false;
        return this;
    }

    /// <summary>
    /// Applies an enhanced desktop starting profile. Unsupported hardware features are disabled with an explanation during renderer creation.
    /// </summary>
    public RendererOptions UseDesktopQuality()
    {
        QualityPreset = RendererQualityPreset.Desktop;
        MsaaSampleCount = 1;
        ShadowMapSize = 2048;
        LocalShadowAtlasSize = 4096;
        LocalShadowSlotBudget = ClusterMath.MaxLocalShadowSlots;
        RsmSize = 512;
        EnableSky = true;
        EnableSsao = true;
        EnableProbeGi = true;
        EnableTaa = true;
        EnableBloom = true;
        EnableSsr = true;
        EnableRayTracedShadows = true;
        EnableRayTracedReflections = true;
        EnableDynamicLighting = true;
        EnableAtmosphere = true;
        return this;
    }

    /// <summary>Opts in to selecting a mobile or desktop profile from the effective device classification.</summary>
    public RendererOptions UseAutomaticQuality()
    {
        QualityPreset = RendererQualityPreset.Automatic;
        return this;
    }

    /// <summary>
    /// Limits renderer feature selection to the intersection of the active device's real capabilities and <paramref name="limits"/>.
    /// This is a planning/emulation limit; it never adds support to the underlying RHI device.
    /// </summary>
    public RendererOptions ConstrainDeviceCapabilities(RHIDeviceCapabilityLimits limits)
    {
        CapabilityLimits = limits;
        return this;
    }
}
