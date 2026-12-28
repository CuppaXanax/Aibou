using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Reload;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering;

/// <summary>Owns the render graph, GPU upload path, shader and material caches, and frame rendering lifecycle for the host.</summary>
public sealed class RendererSubsystem : IEngineSubsystem
{
    private sealed record ResourceInspectionRequest(string ResourceName, int ViewIndex, int MaxBytes);

    private readonly RendererOptions _options;
    private readonly int _localShadowSlotBudget;
    private readonly IRHIDevice _device;
    private readonly RHIDeviceCapabilities _effectiveCapabilities;
    private readonly RendererQualitySelection _qualitySelection;
    private readonly IShaderCompiler? _compiler;
    private readonly IShaderGraphEmitter? _graphEmitter;
    private readonly BuiltInShaderSources? _builtInShaderSources;
    internal IShaderCompiler? Compiler => _compiler;
    internal BuiltInShaderSources? BuiltInShaderSources => _builtInShaderSources;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed",
        Justification = "Shutdown owns ordered teardown and attempts every graph release.")]
    private readonly RenderGraph.RenderGraph _renderGraph;
    private readonly RHITextureHandle[] _screenViewTargets = new RHITextureHandle[ScreenViewCollection.MaxViews];
    private readonly RHITextureDesc[] _screenViewTargetDescs = new RHITextureDesc[ScreenViewCollection.MaxViews];
    private BackBufferClearPass? _backBufferClearPass;
    private ScreenViewTargetClearPass? _screenViewTargetClearPass;
    private ScreenViewOutputClearPass? _screenViewOutputClearPass;
    private ScreenViewCompositePass? _screenViewCompositePass;
    private readonly HdrCapturePass _hdrCapturePass = new();
    private readonly DynamicResolutionController _resolution;
    private bool _hdrCapturePassAttached;
    private int _hdrCaptureRequested;
    private ResourceInspectionRequest? _pendingResourceInspection;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed",
        Justification = "Shutdown owns ordered teardown and attempts every resource-set release.")]
    private readonly RendererResourceSet _resources;
    private readonly GpuResourceUploader _uploader;
    private GpuUploadTicket? _deferredUpload;
    private int _drawCallsLastFrame;
    internal SceneDrawDispatcher Draws => _resources.Draws
        ?? throw new InvalidOperationException("Scene drawing is unavailable for a bare render graph.");
    internal LightingFrameBuilder LightingBuilder => _lightingBuilder
        ?? throw new InvalidOperationException("Lighting is unavailable for a bare render graph.");
    internal HdrEnvironmentGpuData HdrEnvironmentGpu { get; } = new();
    internal ref LightingConstantBlock LightingBlock => ref _lightingBlock;
    internal RHIBufferHandle LightingConstantBuffer => _resources.Draws?.LightingConstantBuffer ?? RHIBufferHandle.Invalid;
    internal ulong LightingConstantBufferOffset => _resources.Draws?.LightingConstantBufferOffset ?? 0;
    internal void SetScreenViewIndex(int viewIndex) => _resources.Draws?.SetViewIndex(viewIndex);
    internal void IncrementDrawCalls() => Interlocked.Increment(ref _drawCallsLastFrame);
    internal int GiFrameCount => _giFrameCount;
    internal float CurrentFrameTimeSeconds => _frameTimeSample.CurrentSeconds;
    internal float PreviousRenderedTimeSeconds => _frameTimeSample.PreviousSeconds;
    internal bool CurrentFrameMotionHistoryAvailable => _frameTimeSample.HasHistory;
    private readonly LightingFrameBuilder? _lightingBuilder;
    private LightingConstantBlock _lightingBlock;

    private ShaderLibrary? _shaderLibrary;
    private MaterialRegistry? _materialRegistry;
    internal Skinning.GpuSkinCache? SkinCache => _resources.SkinCache;
    private readonly RendererMetrics _metrics = new();
    private readonly FrameTimeHistory _frameTimeHistory = new();
    private FrameTimeSample _frameTimeSample;

    /// <summary>Number of distinct deformation palettes uploaded during the most recent frame.</summary>
    public int UniqueSkinnedPalettesLastFrame => _resources.Bones?.UniqueSkinnedPalettesLastFrame ?? 0;
    /// <summary>Matrix slots consumed per bone buffer, including alignment padding.</summary>
    public int BoneMatricesUsedLastFrame => _resources.Bones?.BoneMatrixCountLastFrame ?? 0;
    /// <summary>Effective matrix slot capacity per bone buffer, including alignment padding.</summary>
    public int BoneMatrixCapacity => _resources.Bones?.MaxBonesPerFrame ?? 0;
    /// <summary>Draws skipped because no more distinct palettes could be staged.</summary>
    public int PaletteLimitDropsLastFrame => _resources.Bones?.PaletteLimitDropsLastFrame ?? 0;
    /// <summary>Draws skipped because their full aligned palette did not fit the matrix budget.</summary>
    public int MatrixLimitDropsLastFrame => _resources.Bones?.MatrixLimitDropsLastFrame ?? 0;
    /// <summary>Gets the number of unique deformed meshes pre-skinned in the GPU compute skin cache during the most recent frame.</summary>
    public int SkinCacheMeshesLastFrame => SkinCache?.CachedMeshCountLastFrame ?? 0;
    /// <summary>Gets the total number of pre-skinned vertices written to the GPU compute skin cache during the most recent frame.</summary>
    public uint SkinCacheVerticesLastFrame => SkinCache?.CachedVertexCountLastFrame ?? 0;
    /// <summary>Gets the virtual-geometry page bytes uploaded during the most recent frame.</summary>
    public int VirtualGeometryUploadedBytesLastFrame => _resources.Draws?.VirtualGeometryUploadedBytesLastFrame ?? 0;
    /// <summary>Gets the Hi-Z reduction dispatches recorded for ordinary scene visibility during the most recent frame.</summary>
    public int GpuSceneHiZDispatchesLastFrame => _resources.Draws?.GpuHiZDispatchesLastFrame ?? 0;
    /// <summary>Gets ordinary scene indexed indirect draws recorded after GPU visibility during the most recent frame.</summary>
    public int GpuSceneIndirectDrawsLastFrame => _resources.Draws?.GpuIndirectDrawsLastFrame ?? 0;
    /// <summary>Gets the last completed GPU-readback count of visible objects, or -1 when diagnostics are disabled or unavailable.</summary>
    public int GpuSceneVisibleObjectsLastFrame => _resources.Draws?.GpuVisibleObjectsLastFrame ?? -1;
    /// <summary>Gets the candidate count associated with <see cref="GpuSceneVisibleObjectsLastFrame"/>.</summary>
    public int GpuSceneVisibilityCandidatesLastFrame => _resources.Draws?.GpuVisibilityCandidatesLastFrame ?? -1;
    /// <summary>Staged instances left to vertex skinning because of the cache vertex or dispatch limit.</summary>
    public int SkinCacheCapacityFallbacksLastFrame => SkinCache?.CapacityFallbacksLastFrame ?? 0;
    internal RendererMetrics Metrics => _metrics;
    internal IDeformationProvider? DeformationProvider => _deformationProvider;
    internal void CreateSkinCache()
    {
        if (_compiler is not null)
        {
            _resources.CreateSkinCache(_compiler);
        }
    }
    private int _giFrameCount;
    private uint _lastGiAtlasWidth;
    private uint _lastGiAtlasHeight;
    private bool _initialized;
    private bool _shutdown;

    /// <summary>Gets the stable identifier used to register and diagnose this subsystem.</summary>
    public string Name => "Aibou.Rendering";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => 100;
    /// <summary>Gets the scene.</summary>
    public RenderScene Scene { get; }

    /// <summary>Number of local shadow atlas frames reused from history since renderer creation; increments once per atlas, not per tile.</summary>
    public int LocalShadowCacheHits { get; internal set; }

    /// <summary>Number of local shadow atlas redraws since renderer creation; increments once per atlas, not per tile.</summary>
    public int LocalShadowRedraws { get; internal set; }
    /// <summary>Gets the ordered screen views rendered by this renderer.</summary>
    public ScreenViewCollection ScreenViews { get; } = new();
    /// <summary>Gets the renderer configuration used to create frame resources and select rendering paths.</summary>
    public RendererOptions Options => _options;
    /// <summary>Gets a registered renderer feature by its concrete or interface type, or null when none matches.</summary>
    public T? GetFeature<T>() where T : class, IRendererFeature =>
        _options.Features.OfType<T>().FirstOrDefault();

    /// <summary>Tries to get a registered renderer feature by its concrete or interface type.</summary>
    public bool TryGetFeature<T>(out T? feature) where T : class, IRendererFeature
    {
        feature = GetFeature<T>();
        return feature is not null;
    }
    /// <summary>Gets the real device capabilities intersected with any configured emulation limits.</summary>
    public RHIDeviceCapabilities EffectiveCapabilities => _effectiveCapabilities;
    /// <summary>Gets effective feature decisions, memory estimates, and fallback reasons.</summary>
    public RendererQualitySelection QualitySelection => _qualitySelection;
    internal bool DynamicLightingUsesRayQueries =>
        !_options.ForceDynamicLightingComputeTraversalForTests &&
        _effectiveCapabilities.SupportsRayTracing &&
        _device is IRHIRayTracingCapability;
    /// <summary>
    /// Gets the selected dynamic-lighting path. Bindless HLSL Shader Model 6.6 devices without ray queries
    /// use GPU compute traversal; the raster fallback preserves ordinary forward lighting only.
    /// </summary>
    public Aibou.Rendering.Dynamic.DynamicLightingRuntimePath DynamicLightingRuntimePath =>
        !_options.EnableDynamicLighting
            ? Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.Disabled
            : _effectiveCapabilities.ShaderTarget.IsHlsl &&
                _effectiveCapabilities.BindlessTier > 0 &&
                (_effectiveCapabilities.ShaderModelMajor > 6 ||
                 _effectiveCapabilities.ShaderModelMajor == 6 && _effectiveCapabilities.ShaderModelMinor >= 6) &&
                _compiler is not null
                ? DynamicLightingUsesRayQueries
                    ? Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.GpuPathTracing
                    : Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.GpuComputeTraversal
                : Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.RasterLightingFallback;
    /// <summary>Gets the current output and render-space presentation.</summary>
    public RenderPresentation Presentation => new(_options.Width, _options.Height, _options.RenderWidth, _options.RenderHeight);
    /// <summary>Gets the RHI device.</summary>
    public IRHIDevice RHIDevice => _device;

    /// <summary>
    /// Creates a caller-owned acceleration structure. Hardware queries use synchronous device frames;
    /// issue them between rendered frames, not inside render passes. Missing archive entries never fall back.
    /// </summary>
    public IRayScene CreateRayScene(ReadOnlySpan<RayTriangle> triangles, RayBackend requested, out string? fallbackReason)
    {
        fallbackReason = null;
        if (requested == RayBackend.Cpu)
        {
            return new CpuRayScene(triangles);
        }

        if (requested is not (RayBackend.PreferHardware or RayBackend.Hardware))
        {
            throw new ArgumentOutOfRangeException(nameof(requested));
        }

        var caps = _effectiveCapabilities;
        if (!caps.SupportsRayTracing || _device is not IRHIRayTracingRefitCapability)
        {
            fallbackReason = $"{_device.BackendName} on {caps.AdapterName} does not support refittable inline ray queries.";
        }
        else if (caps.BindlessTier < 1 || caps.ShaderModelMajor < 6 || (caps.ShaderModelMajor == 6 && caps.ShaderModelMinor < 6))
        {
            fallbackReason = "Hardware ray queries require bindless resources and Shader Model 6.6.";
        }
        else if (_compiler is null)
        {
            fallbackReason = "Hardware ray queries require a shader compiler or archive.";
        }
        else
        {
            return new HardwareRayScene(_device, _compiler, triangles);
        }

        if (requested == RayBackend.Hardware)
        {
            throw new NotSupportedException(fallbackReason);
        }

        return new CpuRayScene(triangles);
    }

    /// <summary>Creates a caller-owned GPU reference renderer using this device and its live or packaged shaders.</summary>
    public PathTracer CreateGpuPathTracer(PathScene scene, PathCamera camera, int width, int height,
        int maxBounces = 4, uint seed = 1)
    {
        if (!_effectiveCapabilities.SupportsRayTracing ||
            _device is not IRHIRayTracingCapability ||
            _effectiveCapabilities.BindlessTier < 1 ||
            _effectiveCapabilities.ShaderModelMajor < 6 ||
            _effectiveCapabilities.ShaderModelMajor == 6 && _effectiveCapabilities.ShaderModelMinor < 6)
        {
            throw new NotSupportedException("The effective renderer capabilities do not support GPU path tracing.");
        }

        return new PathTracer(_device, _compiler ?? throw new NotSupportedException("A shader compiler or archive is required."),
            scene, camera, width, height, maxBounces, seed);
    }

    /// <summary>Gets per-instance frame timing, allocation, draw, pipeline, and GPU residency metrics.</summary>
    public RendererMetrics RendererMetrics => _metrics;

    /// <summary>
    /// Gets the modular shader library managing shader assets, preprocessing, and pipeline permutation caches, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public ShaderLibrary? ShaderLibrary => _shaderLibrary;

    /// <summary>
    /// Gets the material template and instance registry, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public MaterialRegistry? Materials => _materialRegistry;

    /// <summary>Gets or sets the draw calls last frame.</summary>
    public int DrawCallsLastFrame
    {
        get => Volatile.Read(ref _drawCallsLastFrame);
        internal set => Volatile.Write(ref _drawCallsLastFrame, value);
    }
    /// <summary>Gets or sets the shadow draws last frame.</summary>
    public int ShadowDrawsLastFrame { get; internal set; }
    /// <summary>Draws skipped by draw-slot or skinning budgets, including <see cref="SkinnedDrawsDroppedLastFrame"/>.</summary>
    public int DrawsDroppedLastFrame { get; internal set; }
    /// <summary>Gets the number of content GPU upload tickets processed during the most recent frame.</summary>
    public int ContentUploadsLastFrame { get; private set; }
    private bool _warnedDrawOverflow;

    /// <summary>Draws skipped by either the distinct palette or matrix limit, counted per pass.</summary>
    public int SkinnedDrawsDroppedLastFrame => _resources.Bones?.SkinnedDrawsDroppedLastFrame ?? 0;
    /// <summary>Gets the render graph passes count.</summary>
    public int RenderGraphPassesCount => _renderGraph.PassCount;
    /// <summary>Gets the render graph passes.</summary>
    public IReadOnlyList<IRenderPass> RenderGraphPasses => _renderGraph.Passes;
    /// <summary>Gets the render graph barriers last frame.</summary>
    public int RenderGraphBarriersLastFrame => _renderGraph.LastFrameBarrierCount;
    /// <summary>Gets the number of render-graph passes recorded concurrently last frame.</summary>
    public int ParallelPassesLastFrame => _renderGraph.LastFrameParallelPassCount;
    /// <summary>Gets CPU timings for the latest frame and GPU timings for the most recently completed GPU frame.</summary>
    public ReadOnlySpan<RenderPassProfileEntry> LastPassProfiles => _renderGraph.LastPassProfiles;
    /// <summary>
    /// Copies the latest completed render graph, pass timings, texture lifetimes, and diagnostics into a detached snapshot.
    /// Call only when a diagnostic capture is needed; snapshot creation allocates and does not run on the rendering hot path.
    /// </summary>
    /// <param name="cpuPassWarningThresholdMs">CPU recording duration above which a pass warning is reported.</param>
    /// <param name="gpuPassWarningThresholdMs">GPU execution duration above which a pass warning is reported.</param>
    public RenderGraphCapture CaptureRenderGraph(
        double cpuPassWarningThresholdMs = 8,
        double gpuPassWarningThresholdMs = 8) =>
        _renderGraph.Capture(
            _device.BackendName,
            _metrics.CpuFrameMilliseconds,
            _metrics.GpuFrameMilliseconds,
            cpuPassWarningThresholdMs,
            gpuPassWarningThresholdMs);

    /// <summary>Requests a bounded RGBA8 or RGBA16F snapshot of a named graph texture in the next rendered frame.</summary>
    /// <remarks>
    /// Request before the frame, then call <see cref="CaptureRenderGraphResourceInspection"/> after it completes.
    /// The graph adds copy-source usage to eligible transient textures as needed; pooled allocations may retain that
    /// usage. Readback is synchronous, waits for GPU completion, and runs only when the requested snapshot is captured.
    /// </remarks>
    /// <param name="resourceName">Exact render-graph texture name.</param>
    /// <param name="viewIndex">Screen-view index, or -1 for a shared resource.</param>
    /// <param name="maxBytes">Maximum RGBA8 byte count, capped at 16 MiB.</param>
    public void RequestRenderGraphResourceInspection(
        string resourceName,
        int viewIndex = -1,
        int maxBytes = 8 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(viewIndex, -1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, RenderGraphResourceInspection.MaximumDataBytes);
        Volatile.Write(ref _pendingResourceInspection, new ResourceInspectionRequest(resourceName, viewIndex, maxBytes));
    }

    /// <summary>Captures the requested graph texture after its frame has completed, or returns null when none was requested.</summary>
    /// <remarks>Texture readback may synchronously wait for GPU completion; call only from a developer inspection path.</remarks>
    public RenderGraphResourceInspection? CaptureRenderGraphResourceInspection() =>
        _renderGraph.CaptureRequestedResourceInspection();
    internal int GiParity { get; private set; }
    internal bool UpdateGiThisFrame { get; private set; }
    internal uint GiAtlasWidth => _lightingBuilder?.GiAtlasWidth ?? 0;
    internal uint GiAtlasHeight => _lightingBuilder?.GiAtlasHeight ?? 0;
    internal RayTracingSceneCache? RayTracingScene { get; private set; }
    /// <summary>
    /// Gets how the ray-tracing scene represented the render scene in the latest frame that traced rays, or the default
    /// value when no ray effect is active.
    /// </summary>
    public Rays.RaySceneDiagnostics RayScene => RayTracingScene?.Diagnostics ?? default;
    internal Dispatch.FrameObjectUploader? FrameObjects => _resources.Draws?.FrameUploader;
    internal bool PackReflectionRoughness { get; set; }
    internal GpuResourceUploader Uploader => _uploader;

    private ReadOnlyMemory<Half> _capturedHdrRgba;
    private int _capturedHdrWidth;
    private int _capturedHdrHeight;

    /// <summary>
    /// Gets the most recently requested HDR capture as tightly packed, row-major RGBA half-float pixels.
    /// Split-screen captures expose the lowest-index captured view. The memory is borrowed and may be overwritten
    /// by the next successful HDR readback, including metering-only frames.
    /// </summary>
    public ReadOnlyMemory<Half> CapturedHdrRgba => _capturedHdrRgba;
    /// <summary>Gets the width of <see cref="CapturedHdrRgba"/>, or zero before a capture is available.</summary>
    public int CapturedHdrWidth => _capturedHdrWidth;
    /// <summary>Gets the height of <see cref="CapturedHdrRgba"/>, or zero before a capture is available.</summary>
    public int CapturedHdrHeight => _capturedHdrHeight;

    /// <summary>Requests an HDR color capture from the next rendered frame, before display tone mapping.</summary>
    public void RequestHdrCapture() => Interlocked.Exchange(ref _hdrCaptureRequested, 1);

    /// <summary>
    /// Initializes a renderer with the active graphics backend and its optional shader services.
    /// </summary>
    /// <param name="options">The renderer configuration.</param>
    /// <param name="device">The active graphics device.</param>
    /// <param name="compiler">The active shader compiler.</param>
    /// <param name="content">The optional content manager.</param>
    /// <param name="deformationProvider">The optional deformation provider.</param>
    /// <param name="shaderSourceOverride">The optional shader source override.</param>
    /// <param name="graphEmitter">The active RHI backend's graph emitter.</param>
    public RendererSubsystem(
        RendererOptions options,
        IRHIDevice device,
        IShaderCompiler? compiler = null,
        IContentManager? content = null,
        IDeformationProvider? deformationProvider = null,
        IShaderSourceProvider? shaderSourceOverride = null,
        IShaderGraphEmitter? graphEmitter = null)
    {
        _effectiveCapabilities = options.CapabilityLimits is { } limits
            ? device.Capabilities.Constrain(limits)
            : device.Capabilities;
        _qualitySelection = RendererQualitySelector.Select(
            options.ForQualitySelection(), _effectiveCapabilities, device is IRHIRayTracingCapability, compiler is not null);
        _resolution = new DynamicResolutionController(
            minimumScale: System.Math.Min(0.5, _qualitySelection.MaximumRenderScale),
            maximumScale: _qualitySelection.MaximumRenderScale);
        options.Validate();
        if (options.MsaaSampleCount > _effectiveCapabilities.MaxTextureSampleCount)
        {
            throw new NotSupportedException(
                $"The effective RHI capabilities support at most {_effectiveCapabilities.MaxTextureSampleCount} scene attachment samples, not {options.MsaaSampleCount}.");
        }
        _localShadowSlotBudget = options.LocalShadowSlotBudget;
        // Capture archives record whatever is requested; only cooked archives carry settings to verify.
        if (compiler is ShaderVariantArchive { IsPackaged: true } archive)
        {
            RHIDeviceCapabilities capabilities = _effectiveCapabilities;
            archive.VerifyRuntimeConfiguration(
                RendererShaderConfiguration.GetCookRelevantOptions(options),
                new ShaderVariantCapabilityTier(
                    "runtime",
                    capabilities.MeshShaderTier > 0,
                    capabilities.SupportsRayTracing && device is IRHIRayTracingCapability,
                    capabilities.ShaderModelMajor > 6 ||
                        capabilities.ShaderModelMajor == 6 && capabilities.ShaderModelMinor >= 6));
        }
        if (options.MeshFirstUse == MeshFirstUsePolicy.QueuedOnly && content is null)
        {
            throw new ArgumentException("Queued-only mesh first use requires a content manager to provide queued uploads.", nameof(content));
        }

        _options = options;
        _device = device;
        _compiler = compiler;
        _graphEmitter = graphEmitter;
        _builtInShaderSources = graphEmitter is null ? null : BuiltInShaders.CreateSources(graphEmitter);
        _content = content;
        _deformationProvider = deformationProvider;
        _lightingBuilder = options.UseDefault3DPasses ? new LightingFrameBuilder() : null;
        int sceneCapacity = options.UseDefault3DPasses ? options.MaxSceneInstances : 1;
        Scene = new RenderScene(sceneCapacity);
        if (options.ScreenSpaceOutlineColor != Vector3.Zero)
        {
            Scene.ScreenSpaceOutlineColor = options.ScreenSpaceOutlineColor;
        }

        _renderGraph = new RenderGraph.RenderGraph(device);
        Scene.Camera.ViewportWidth = options.RenderWidth;
        Scene.Camera.ViewportHeight = options.RenderHeight;
        _resources = new RendererResourceSet(this, device, options, Scene, content, deformationProvider);
        _uploader = _resources.Uploader;

        if (_compiler is not null)
        {
            _shaderLibrary = new ShaderLibrary(_device, _compiler, shaderSourceOverride, _options.IncludeBuiltInShaders, _graphEmitter);
            _shaderLibrary.Pipelines.SampleCount = options.MsaaSampleCount;
            _materialRegistry = new MaterialRegistry(_shaderLibrary, _content);
        }
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Built-in render pass ownership transfers to _renderGraph, which disposes them on shutdown.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Initialization rollback must dispose all partially constructed renderer services before rethrowing.")]
    public void Initialize(IAibouServiceProvider services)
    {
        ObjectDisposedException.ThrowIf(_shutdown, this);
        if (_initialized)
        {
            return;
        }

        try
        {
            InitializeCore(services);
        }
        catch (Exception initializationFailure)
        {
            try
            { Shutdown(); }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException("Renderer initialization and rollback both failed.",
                    initializationFailure, cleanupFailure);
            }
            throw;
        }
    }

    private void InitializeCore(IAibouServiceProvider services)
    {
        if (_options.UseDefault3DPasses)
        {
            _resources.Initialize();
            _metrics.UpdateGpuResidency(_uploader.ResidentBytes, _uploader.ResidentResources);
            RenderPassComposition composition = DefaultRenderPassComposer.Compose(this, _options, _device);
            RayTracingScene = composition.RayTracingScene;
            using (composition.Recipe)
            {
                ConfigureFeatures(composition.Recipe);
                composition.Recipe.AddTo(_renderGraph);
            }
        }
        else
        {
            using var recipe = new RenderPassRecipe();
            if (_options.ClearColor.HasValue)
            {
                _backBufferClearPass = new BackBufferClearPass(_options.ClearColor.Value);
                recipe.Add(_backBufferClearPass);
            }
            ConfigureFeatures(recipe);
            recipe.AddTo(_renderGraph);
        }

        // Discover externally registered custom passes (2D, voxel, or custom 3D passes)
        foreach (var customPass in services.GetServices<IRenderPass>())
        {
            _renderGraph.AddPass(customPass, ownsPass: false);
        }

        if (_options.UseDefault3DPasses)
        {
            foreach (var pass in _renderGraph.Passes)
            {
                _resources.Draws!.AttachPass(pass);
            }

            _resources.Draws!.ConfigureMainOverride(enabled: false);
            foreach (var pass in _renderGraph.Passes)
            {
                InitializeBuiltInPass(pass);
            }
        }
        _initialized = true;
    }

    private void ConfigureFeatures(RenderPassRecipe recipe)
    {
        var context = new RendererFeaturePassContext(this, recipe);
        foreach (IRendererFeature feature in _options.Features)
        {
            feature.ConfigurePasses(context);
        }
    }

    /// <summary>Applies a completed frame's timing between frames, keeping the TAA output at display resolution.</summary>
    public bool UpdateDynamicResolution(double frameTimeMilliseconds, double targetMilliseconds = 16.67)
    {
        if (!double.IsFinite(targetMilliseconds) || targetMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetMilliseconds));
        }
        if (!_options.UseDefault3DPasses || !_options.EnableTaa || _options.EnableRetroPost)
        {
            throw new InvalidOperationException("Dynamic resolution requires the standard 3D renderer with TAA and no retro post pass.");
        }

        if (_resolution.Current.Width == 0)
        {
            _resolution.Reset(_options.Width, _options.Height);
        }
        var state = _resolution.Update(frameTimeMilliseconds * 16.67 / targetMilliseconds, _options.Width, _options.Height);
        bool reduced = state.Width < _options.Width && state.Height < _options.Height;
        uint width = reduced ? state.Width : _options.Width;
        uint height = reduced ? state.Height : _options.Height;
        bool changed = width != _options.RenderWidth || height != _options.RenderHeight;
        if (changed)
        {
            _device.WaitIdle();
            _options.InternalWidth = reduced ? width : 0;
            _options.InternalHeight = reduced ? height : 0;
            Scene.Camera.ViewportWidth = width;
            Scene.Camera.ViewportHeight = height;
            _renderGraph.ClearTransientPool();
            ReleaseScreenViewTargets();
            ResetTemporalHistory();
            Scene.ResetMotionHistory();
            _giFrameCount = 0;
        }

        return changed;
    }

    /// <summary>Resizes the surface to the specified pixel dimensions.</summary>
    public void Resize(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        if (width == _options.Width && height == _options.Height)
        {
            return;
        }

        _options.Width = width;
        _options.Height = height;
        Scene.Camera.ViewportWidth = _options.RenderWidth;
        Scene.Camera.ViewportHeight = _options.RenderHeight;
        _renderGraph.ClearTransientPool();
        ReleaseScreenViewTargets();
        ResetTemporalHistory();

        _device.ResizeSwapChain(width, height);
        if (_lightingBuilder is not null)
        {
            _lightingBuilder.IblDirty = true;
        }

        _giFrameCount = 0;
    }

    private void ResetTemporalHistory()
    {
        foreach (var pass in _renderGraph.Passes)
        {
            if (pass is RetroPostPass retro)
            {
                retro.ResetHistory();
            }
            else if (pass is TaaPass taa)
            {
                taa.ResetHistory();
            }
            else if (pass is AtmospherePass atmosphere)
            {
                atmosphere.ResetHistory();
            }
            else if (pass is HybridReflectionResolvePass reflections)
            {
                reflections.ResetHistory();
            }
        }
    }

    /// <summary>
    /// Reloads modular shader variants and built-in post/lighting pipelines transactionally, preserving active pipelines if compilation fails.
    /// </summary>
    /// <param name="customMain">Optional module providing MainVS, MainPS, ShadowVS, RsmVS and RsmPS.</param>
    /// <param name="customPost">Optional module providing PostVS and PostPS.</param>
    public void ReloadShaders(GeneratedShaderModule? customMain = null, GeneratedShaderModule? customPost = null)
    {
        // Validate user overrides before replacing any active pass pipeline.
        MainOverride? main = null;
        (ShaderCompileResult Vertex, ShaderCompileResult Pixel)? post = null;
        if (_options.UseDefault3DPasses && (customMain != null || customPost != null))
        {
            var compiler = _compiler ?? throw new InvalidOperationException("A shader compiler is required.");
            ShaderCompileResult Compile(GeneratedShaderModule module, string entryName, ShaderStage stage)
            {
                ShaderContract contract = module.Contract ??
                    throw new InvalidOperationException($"Shader override '{module.Name}' has no typed contract.");
                GeneratedShaderEntry entry = module.FindEntry(entryName) ??
                    throw new ArgumentException($"Shader override '{module.Name}' has no entry '{entryName}'.");
                var reference = new ShaderEntryReference(
                    Guid.Parse(contract.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
                var request = module.CreateShaderCompileRequest(_device, reference);
                if (request.Stage != stage)
                {
                    throw new ArgumentException($"Override '{module.Name}.{entryName}' must be a {stage} shader.");
                }
                return compiler.Compile(request);
            }
            if (customMain != null)
            {
                main = new MainOverride(
                    Compile(customMain, "MainVS", ShaderStage.Vertex), Compile(customMain, "MainPS", ShaderStage.Pixel),
                    Compile(customMain, "ShadowVS", ShaderStage.Vertex),
                    Compile(customMain, "RsmVS", ShaderStage.Vertex), Compile(customMain, "RsmPS", ShaderStage.Pixel));
            }
            if (customPost != null)
            {
                post = (Compile(customPost, "PostVS", ShaderStage.Vertex), Compile(customPost, "PostPS", ShaderStage.Pixel));
            }
        }

        if (customMain is null && _shaderLibrary is not null)
        {
            if (!_shaderLibrary.Pipelines.Reload())
            {
                string summary = string.Join("; ", _shaderLibrary.Pipelines.LastReloadErrors);
                throw new InvalidOperationException($"Shader reload failed: {summary}");
            }
        }

        if (!_options.UseDefault3DPasses)
        {
            return;
        }

        _resources.Draws!.ConfigureMainOverride(main != null);
        foreach (var pass in _renderGraph.Passes)
        {
            InitializeBuiltInPass(pass, main, post);
        }
    }

    internal void RebuildDisplayOutputPipelines(RHIFormat previousFormat)
    {
        if (!_initialized)
        {
            return;
        }

        ReleaseScreenViewTargets();
        _renderGraph.ClearTransientPool();
        ResetTemporalHistory();
        foreach (IRenderPass pass in _renderGraph.Passes)
        {
            if (previousFormat != _device.BackBufferFormat)
            {
                switch (pass)
                {
                    case IntegerUpscalePass upscale:
                        upscale.InvalidateOutputPipeline();
                        break;
                    case IOutputFormatListener overlay:
                        overlay.InvalidateOutputPipelines(previousFormat);
                        break;
                    case SpriteBatchPass sprites:
                        sprites.InvalidateOutputPipelines(previousFormat);
                        break;
                    case VirtualizedGeometryPass virtualizedGeometry:
                        virtualizedGeometry.RebuildOutputPipeline();
                        break;
                }
            }
            InitializeBuiltInPass(pass);
        }
    }

    internal sealed record MainOverride(ShaderCompileResult MainVS, ShaderCompileResult MainPS,
        ShaderCompileResult ShadowVS, ShaderCompileResult RsmVS, ShaderCompileResult RsmPS);

    private void InitializeBuiltInPass(IRenderPass pass, MainOverride? customMain = null,
        (ShaderCompileResult Vertex, ShaderCompileResult Pixel)? customPost = null)
    {
        if (pass is PostProcessPass post && customPost is { } compiled)
        {
            post.InitializeOverride(this, compiled.Vertex, compiled.Pixel);
        }
        else if (pass is IManagedPipelinePass pipelinePass)
        {
            pipelinePass.Initialize(this);
        }

        switch (pass)
        {
            case MainGeometryPass main:
                main.InitializeMainOverride(this, customMain);
                break;
            case ShadowMapPass shadow:
                shadow.InitializeMainOverride(this, customMain);
                break;
            case ReflectiveShadowMapPass rsm:
                rsm.InitializeMainOverride(this, customMain);
                break;
        }
    }

    private void EnsureScreenViewCompositePass(bool enabled)
    {
        if (enabled && _screenViewCompositePass is null)
        {
            Color4 clearColor = _options.ClearColor ?? Color4.Black;
            if (_backBufferClearPass is null)
            {
                _screenViewTargetClearPass = new ScreenViewTargetClearPass(clearColor);
                _renderGraph.AddPass(_screenViewTargetClearPass);
            }
            _screenViewOutputClearPass = new ScreenViewOutputClearPass(clearColor);
            _screenViewCompositePass = new ScreenViewCompositePass(this);
            _renderGraph.AddPass(_screenViewOutputClearPass);
            _renderGraph.AddPass(_screenViewCompositePass);
        }
        else if (!enabled && _screenViewCompositePass is { } composite)
        {
            _renderGraph.RemovePass(composite);
            _renderGraph.RemovePass(_screenViewOutputClearPass!);
            if (_screenViewTargetClearPass is { } targetClear)
            {
                _renderGraph.RemovePass(targetClear);
            }
            _screenViewCompositePass = null;
            _screenViewOutputClearPass = null;
            _screenViewTargetClearPass = null;
        }
    }

    private RHITextureHandle GetScreenViewTarget(int viewIndex, uint width, uint height)
    {
        var desc = new RHITextureDesc(
            width,
            height,
            _device.BackBufferFormat,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc,
            DebugName: $"ScreenView_{viewIndex}");
        if (_screenViewTargets[viewIndex].IsValid &&
            _screenViewTargetDescs[viewIndex].Width == desc.Width &&
            _screenViewTargetDescs[viewIndex].Height == desc.Height &&
            _screenViewTargetDescs[viewIndex].Format == desc.Format &&
            _screenViewTargetDescs[viewIndex].Usage == desc.Usage)
        {
            return _screenViewTargets[viewIndex];
        }

        if (_screenViewTargets[viewIndex].IsValid)
        {
            _device.DestroyTexture(_screenViewTargets[viewIndex]);
        }

        _screenViewTargets[viewIndex] = _device.CreateTexture(desc);
        _screenViewTargetDescs[viewIndex] = desc;
        return _screenViewTargets[viewIndex];
    }

    private void ReleaseScreenViewTargets()
    {
        for (int i = 0; i < _screenViewTargets.Length; i++)
        {
            if (_screenViewTargets[i].IsValid)
            {
                _device.DestroyTexture(_screenViewTargets[i]);
                _screenViewTargets[i] = RHITextureHandle.Invalid;
                _screenViewTargetDescs[i] = default;
            }
        }
    }

    private void GetViewDimensions(
        ScreenView view,
        out System.Drawing.Rectangle pixelRect,
        out uint outputWidth,
        out uint outputHeight,
        out uint renderWidth,
        out uint renderHeight)
    {
        pixelRect = view.GetPixelRect(_options.Width, _options.Height);
        outputWidth = (uint)Math.Max(0, pixelRect.Width);
        outputHeight = (uint)Math.Max(0, pixelRect.Height);
        double scaleX = _options.UseInternalResolution
            ? (double)_options.InternalWidth / _options.Width
            : 1.0;
        double scaleY = _options.UseInternalResolution
            ? (double)_options.InternalHeight / _options.Height
            : 1.0;
        renderWidth = (uint)Math.Max(1, (int)Math.Round(outputWidth * scaleX, MidpointRounding.AwayFromZero));
        renderHeight = (uint)Math.Max(1, (int)Math.Round(outputHeight * scaleY, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Asynchronously reloads modular shader variants without blocking the calling thread.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if reload succeeded; <see langword="false"/> if compilation failed and prior pipelines were preserved.</returns>
    public Task<bool> ReloadShadersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_shaderLibrary is null)
        {
            return Task.FromResult(false);
        }

        bool ok = _shaderLibrary.Pipelines.Reload();
        return Task.FromResult(ok);
    }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        if (!_initialized)
        {
            return;
        }
        foreach (IRendererFeature feature in _options.Features)
        {
            feature.OnBeforeFrame(this, Scene, context.FrameIndex);
        }
        FrameObjectUploader.ValidateLocalShadowSlotBudget(_localShadowSlotBudget, _options.LocalShadowSlotBudget);

        bool captureRequested = Interlocked.Exchange(ref _hdrCaptureRequested, 0) != 0;
        PhysicalImagingSettings? imaging = Scene.Imaging;
        bool meterHdr = imaging?.RequiresMetering == true;
        bool captureActive = captureRequested || meterHdr;
        _renderGraph.SetRgba16FloatReadbackEnabled(captureActive);
        _hdrCapturePass.BeginFrame(captureActive);
        if (captureActive != _hdrCapturePassAttached)
        {
            if (captureActive)
            {
                _renderGraph.AddPass(_hdrCapturePass, ownsPass: false);
            }
            else
            {
                _renderGraph.RemovePass(_hdrCapturePass, dispose: false);
            }

            _hdrCapturePassAttached = captureActive;
        }

        if (captureRequested)
        {
            _capturedHdrRgba = ReadOnlyMemory<Half>.Empty;
            _capturedHdrWidth = 0;
            _capturedHdrHeight = 0;
        }

        long frameStart = Stopwatch.GetTimestamp();
        long allocationStart = GC.GetAllocatedBytesForCurrentThread();
        long pipelineMissesAtStart = _shaderLibrary?.Pipelines.MissCount ?? 0;
        _frameTimeSample = _frameTimeHistory.BeginFrame(
            context.FrameIndex, context.TotalTimeSeconds, Scene.MotionHistoryResetVersion);
        if (!_frameTimeSample.HasHistory)
        {
            Scene.ResetMotionHistory();
            ResetTemporalHistory();
        }

        if (_options.UseDefault3DPasses)
        {
            Scene.ValidateFrameCapacities();
        }

        int enabledViewCount = 0;
        int firstEnabledView = -1;
        for (int i = 0; i < ScreenViews.Count; i++)
        {
            if (!ScreenViews[i].Enabled)
            {
                continue;
            }

            firstEnabledView = firstEnabledView < 0 ? i : firstEnabledView;
            enabledViewCount++;
        }

        if (enabledViewCount > 1 && Scene.ViewCount > 0)
        {
            throw new InvalidOperationException("Portals in split-screen are not supported yet; clear RenderScene.Views or use one enabled screen view.");
        }

        EnsureScreenViewCompositePass(enabledViewCount > 0);

        DrawCallsLastFrame = 0;
        ShadowDrawsLastFrame = 0;
        DrawsDroppedLastFrame = 0;
        ContentUploadsLastFrame = 0;
        int frameSlot = (int)(context.FrameIndex % RendererResourceSet.FrameSlotCount);
        _resources.Bones?.BeginFrame(frameSlot);
        SkinCache?.BeginFrame(frameSlot);
        _resources.Draws?.BeginFrame(frameSlot);

        if (_content is not null && _options.UseDefault3DPasses)
        {
            long start = Stopwatch.GetTimestamp();
            long bytes = 0;
            for (int i = 0; i < _options.MaxContentUploadsPerFrame; i++)
            {
                if (i > 0 && _options.ContentUploadTimeBudget > TimeSpan.Zero &&
                    Stopwatch.GetElapsedTime(start) >= _options.ContentUploadTimeBudget)
                {
                    break;
                }

                if (_deferredUpload is not { } ticket && !_content.TryDequeueUpload(out ticket))
                {
                    break;
                }

                _deferredUpload = null;
                var handle = new AssetHandle<AibouMesh>(ticket.AssetId);
                if (ticket.Kind != AssetKind.Mesh || ticket.Version != _content.GetMeshVersion(handle) ||
                    !_content.TryGetMesh(handle, out var mesh) || mesh is null)
                {
                    continue;
                }

                long limit = _options.MaxContentUploadBytesPerFrame;
                if (bytes > 0 && limit > 0 && mesh.EstimatedCpuBytes > limit - bytes)
                {
                    _deferredUpload = ticket;
                    break;
                }
                _uploader.EnsureMeshUploaded(ticket.AssetId, mesh);
                bytes += mesh.EstimatedCpuBytes;
                ContentUploadsLastFrame++;
            }
        }

        CameraState sceneCameraBeforeViews = Scene.Camera;
        ScreenView? preparedFirstView = null;
        if (enabledViewCount == 0)
        {
            Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter || _options.EnableTaa);
        }
        else
        {
            preparedFirstView = ScreenViews[firstEnabledView];
            Scene.Camera = preparedFirstView.Camera;
            GetViewDimensions(preparedFirstView, out _, out _, out _, out uint firstRenderWidth, out uint firstRenderHeight);
            Scene.Camera.ViewportWidth = firstRenderWidth;
            Scene.Camera.ViewportHeight = firstRenderHeight;
            Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter || _options.EnableTaa);
            preparedFirstView.Camera = Scene.Camera;
        }

        if (_options.UseDefault3DPasses)
        {
            _lightingBuilder!.Build(Scene, _options, ref _lightingBlock);
            if (_lightingBuilder.GiAtlasWidth != _lastGiAtlasWidth || _lightingBuilder.GiAtlasHeight != _lastGiAtlasHeight)
            {
                _lastGiAtlasWidth = _lightingBuilder.GiAtlasWidth;
                _lastGiAtlasHeight = _lightingBuilder.GiAtlasHeight;
                _giFrameCount = 0;
            }
        }

        _device.BeginFrame();
        _resources.Draws?.CompleteGpuVisibilityReadback(frameSlot);

        if (_options.UseDefault3DPasses)
        {
            HdrEnvironmentGpu.Update(_device, Scene.Environment, _effectiveCapabilities);
            _resources.Draws!.SetViewIndex(-1);
            _resources.Draws!.UploadClusterLightingBuffers();
            _resources.Draws.UploadLightingConstants();
            _resources.Draws.PrepareFrameObjects(Scene);
            _resources.Draws.PrepareVirtualGeometryFrame(Scene, context.FrameIndex);
        }
        var cmd = _device.AcquireCommandList(RHIQueueType.Graphics);

        bool updateGi = _options.UseDefault3DPasses && _options.EnableProbeGi
            && (_giFrameCount == 0 || context.FrameIndex == 0
                || _options.RsmUpdateInterval <= 1
                || (context.FrameIndex % _options.RsmUpdateInterval) == 0);
        UpdateGiThisFrame = updateGi;
        if (updateGi && _giFrameCount > 0)
        {
            GiParity ^= 1;
        }

        if (Interlocked.Exchange(ref _pendingResourceInspection, null) is { } request)
        {
            _renderGraph.RequestResourceInspection(request.ResourceName, request.ViewIndex, request.MaxBytes);
        }
        _renderGraph.BeginFrame();
        var backBuffer = _device.GetBackBufferTexture();
        _renderGraph.ImportExternalTexture(
            "BackBuffer",
            backBuffer,
            _device.HasSwapChain ? RHIResourceState.Present : RHIResourceState.RenderTarget);

        if (enabledViewCount == 0)
        {
            _renderGraph.CompileAndExecuteForRenderer(cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds);
            cmd = _renderGraph.LastCommandList;
        }
        else
        {
            try
            {
                Scene.Camera = preparedFirstView!.Camera;
                _renderGraph.CompileAndExecuteScoped(
                    cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds,
                    RenderPassScope.BeforeViews, -1,
                    _options.RenderWidth, _options.RenderHeight, _options.PostWidth, _options.PostHeight,
                    _options.Width, _options.Height, uint.MaxValue);
                cmd = _renderGraph.LastCommandList;

                for (int i = 0; i < ScreenViews.Count; i++)
                {
                    ScreenView view = ScreenViews[i];
                    if (!view.Enabled)
                    {
                        continue;
                    }

                    GetViewDimensions(view, out System.Drawing.Rectangle pixelRect,
                        out uint outputWidth, out uint outputHeight,
                        out uint renderWidth, out uint renderHeight);
                    if (outputWidth == 0 || outputHeight == 0)
                    {
                        continue;
                    }

                    if (!ReferenceEquals(view, preparedFirstView))
                    {
                        Scene.Camera = view.Camera;
                        Scene.Camera.ViewportWidth = renderWidth;
                        Scene.Camera.ViewportHeight = renderHeight;
                        Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter || _options.EnableTaa);
                        view.Camera = Scene.Camera;
                        if (_options.UseDefault3DPasses)
                        {
                            _lightingBuilder!.Build(Scene, _options, ref _lightingBlock, preserveLocalShadowSelection: true);
                        }
                    }

                    SetScreenViewIndex(i);
                    if (_options.UseDefault3DPasses)
                    {
                        _resources.Draws!.UploadLightingConstants();
                    }

                    uint postWidth = _options.UseTemporalUpscaling ? outputWidth : renderWidth;
                    uint postHeight = _options.UseTemporalUpscaling ? outputHeight : renderHeight;
                    RHITextureHandle viewTarget = GetScreenViewTarget(i, outputWidth, outputHeight);
                    _renderGraph.ImportExternalTexture("BackBuffer", viewTarget, RHIResourceState.RenderTarget, i);
                    _renderGraph.CompileAndExecuteScoped(
                        cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds,
                        RenderPassScope.PerView, i, renderWidth, renderHeight, postWidth, postHeight,
                        outputWidth, outputHeight, view.CullMask);
                    cmd = _renderGraph.LastCommandList;
                }

                Scene.Camera = sceneCameraBeforeViews;
                SetScreenViewIndex(-1);
                _renderGraph.CompileAndExecuteScoped(
                    cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds,
                    RenderPassScope.AfterViews, -1,
                    _options.RenderWidth, _options.RenderHeight, _options.PostWidth, _options.PostHeight,
                    _options.Width, _options.Height, uint.MaxValue);
                cmd = _renderGraph.LastCommandList;
            }
            finally
            {
                Scene.Camera = sceneCameraBeforeViews;
                SetScreenViewIndex(-1);
            }
        }

        _resources.Draws?.FinalizeGpuVisibilityReadback(cmd);
        _device.Submit(cmd);
        _device.EndFrame();
        _device.Present(vsync: _options.VSync);
        Scene.CommitRenderedMotionHistory();
        _frameTimeHistory.CommitRenderedFrame(Scene.MotionHistoryResetVersion);
        _metrics.UpdateGpuResidency(_uploader.ResidentBytes, _uploader.ResidentResources);
        _metrics.RecordFrame(
            Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds,
            _device.LastGpuFrameTimeMs,
            GC.GetAllocatedBytesForCurrentThread() - allocationStart,
            DrawCallsLastFrame,
            System.Math.Max(0, (_shaderLibrary?.Pipelines.MissCount ?? pipelineMissesAtStart) - pipelineMissesAtStart),
            Scene.ActiveInstanceCount);

        if (DrawsDroppedLastFrame > 0 && !_warnedDrawOverflow)
        {
            _warnedDrawOverflow = true;
            System.Diagnostics.Trace.TraceWarning(
                $"[Aibou.Rendering] Frame dropped {DrawsDroppedLastFrame} draw(s) by budget: " +
                $"MaxDrawsPerFrame: {DrawsDroppedLastFrame - SkinnedDrawsDroppedLastFrame}, " +
                $"MaxSkinnedPalettesPerFrame: {PaletteLimitDropsLastFrame}, " +
                $"MaxBoneMatricesPerFrame: {MatrixLimitDropsLastFrame} (capacity {BoneMatrixCapacity}).");
        }

        if (updateGi)
        {
            _giFrameCount++;
        }

        if (captureRequested || meterHdr)
        {
            try
            {
                CompleteHdrCapture(captureRequested, meterHdr, imaging, context);
            }
            finally
            {
                _hdrCapturePass.EndFrame();
            }
        }
    }

    private void CompleteHdrCapture(
        bool captureRequested,
        bool meterHdr,
        PhysicalImagingSettings? imaging,
        FrameContext context)
    {
        Half[]? capturedPixels = null;
        int capturedWidth = 0;
        int capturedHeight = 0;
        try
        {
            for (int viewIndex = 0; viewIndex < ScreenViewCollection.MaxViews; viewIndex++)
            {
                if (!_hdrCapturePass.TryGetCapture(viewIndex, out RHITextureHandle texture, out uint expectedWidth, out uint expectedHeight))
                {
                    continue;
                }

                int elementCount = checked((int)((ulong)expectedWidth * expectedHeight * 4));
                Half[] rgba = _hdrCapturePass.GetReadbackBuffer(viewIndex, elementCount);
                if (!_device.TryReadbackRgba16Float(texture, rgba, out uint width, out uint height))
                {
                    throw new NotSupportedException(
                        $"HDR capture is not supported for the active texture or backend '{_device.BackendName}'.");
                }

                if (width != expectedWidth || height != expectedHeight)
                {
                    throw new InvalidOperationException(
                        $"HDR readback returned {width}x{height}; expected {expectedWidth}x{expectedHeight}.");
                }

                if (captureRequested && capturedPixels is null)
                {
                    capturedPixels = rgba;
                    capturedWidth = checked((int)width);
                    capturedHeight = checked((int)height);
                }

                if (meterHdr && imaging?.RequiresMetering == true)
                {
                    imaging.ActiveViewIndex = viewIndex;
                    imaging.MeterFrame(rgba, viewIndex, context.FrameIndex,
                        context.TotalTimeSeconds, Scene.MotionHistoryResetVersion);
                }

                if (!meterHdr)
                {
                    break;
                }
            }

            if (captureRequested && capturedPixels is null)
            {
                throw new NotSupportedException("HDR capture did not produce a per-view HDR color texture.");
            }

            if (capturedPixels is not null)
            {
                _capturedHdrRgba = capturedPixels;
                _capturedHdrWidth = capturedWidth;
                _capturedHdrHeight = capturedHeight;
            }
        }
        finally
        {
            if (meterHdr && imaging is not null)
            {
                imaging.ActiveViewIndex = 0;
            }
        }
    }

    /// <summary>Uploads a content texture to the GPU if necessary.</summary>
    public Sprites.SpriteTexture GetOrUploadTexture(AssetHandle<AibouTexture> handle, bool generateMips = false)
    {
        Sprites.SpriteTexture texture = _uploader.GetOrUploadTexture(handle, generateMips);
        _metrics.UpdateGpuResidency(_uploader.ResidentBytes, _uploader.ResidentResources);
        return texture;
    }

    internal void ExecuteSkinCache(IRHICommandList cmd)
    {
        if (SkinCache is not null && _resources.Bones is not null)
        {
            SkinCache.DispatchFrame(cmd, Scene, Draws.FrameUploader, _resources.Bones, _uploader);
        }
    }

    /// <summary>Waits for the device to become idle and releases all renderer-owned resources, even if a release fails.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1031:Do not catch general exception types",
        Justification = "Renderer teardown attempts all independent resource releases and rethrows the first failure afterward.")]
    public void Shutdown()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        Exception? firstFailure = null;
        Cleanup(_device.WaitIdle);
        Cleanup(_renderGraph.Dispose);
        Cleanup(ReleaseScreenViewTargets);
        Cleanup(HdrEnvironmentGpu.Dispose);
        if (RayTracingScene is not null)
        {
            Cleanup(RayTracingScene.Dispose);
        }

        RayTracingScene = null;
        Cleanup(_resources.Dispose);
        if (_shaderLibrary is not null)
        {
            Cleanup(_shaderLibrary.Pipelines.Clear);
        }

        _metrics.UpdateGpuResidency(0, 0);
        _initialized = false;
        Cleanup(_metrics.Shutdown);
        var disposedFeatures = new HashSet<IRendererFeature>(ReferenceEqualityComparer.Instance);
        foreach (IRendererFeature feature in _options.Features)
        {
            if (disposedFeatures.Add(feature))
            {
                Cleanup(feature.Dispose);
            }
        }
        if (firstFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        void Cleanup(Action cleanup)
        {
            try
            { cleanup(); }
            catch (Exception ex) { firstFailure ??= ex; }
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed",
        Justification = "Shutdown owns ordered teardown and attempts every renderer resource even when a release fails.")]
    public void Dispose() => Shutdown();
}
