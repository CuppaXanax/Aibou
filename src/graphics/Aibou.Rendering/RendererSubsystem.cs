using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Reload;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>Owns the render graph, GPU upload path, shader and material caches, and frame rendering lifecycle for the host.</summary>
public sealed class RendererSubsystem : IEngineSubsystem
{
    private readonly RendererOptions _options;
    private readonly IRhiDevice _device;
    private readonly IShaderCompiler? _compiler;
    private readonly IShaderGraphEmitter? _graphEmitter;
    private readonly BuiltInShaderSources? _builtInShaderSources;
    internal IShaderCompiler? Compiler => _compiler;
    internal BuiltInShaderSources? BuiltInShaderSources => _builtInShaderSources;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;

    private readonly RenderGraph.RenderGraph _renderGraph;
    private readonly GpuResourceUploader _uploader;
    private GpuUploadTicket? _deferredUpload;
    private readonly BonePaletteAllocator? _bones;
    private readonly SceneDrawDispatcher? _draws;
    internal SceneDrawDispatcher Draws => _draws
        ?? throw new InvalidOperationException("Scene drawing is unavailable for a bare render graph.");
    internal LightingFrameBuilder LightingBuilder => _lightingBuilder;
    internal ref LightingConstantBlock LightingBlock => ref _lightingBlock;
    internal RhiBufferHandle LightingConstantBuffer => _draws?.LightingConstantBuffer ?? RhiBufferHandle.Invalid;
    internal void IncrementDrawCalls() => DrawCallsLastFrame++;
    internal int GiFrameCount => _giFrameCount;
    private readonly LightingFrameBuilder _lightingBuilder = new();
    private LightingConstantBlock _lightingBlock;

    private ShaderLibrary? _shaderLibrary;
    private MaterialRegistry? _materialRegistry;
    private Skinning.GpuSkinCache? _skinCache;

    /// <summary>Number of distinct deformation palettes uploaded during the most recent frame.</summary>
    public int UniqueSkinnedPalettesLastFrame => _bones?.UniqueSkinnedPalettesLastFrame ?? 0;
    /// <summary>Gets the number of unique deformed meshes pre-skinned in the GPU compute skin cache during the most recent frame.</summary>
    public int SkinCacheMeshesLastFrame => _skinCache?.CachedMeshCountLastFrame ?? 0;
    /// <summary>Gets the total number of pre-skinned vertices written to the GPU compute skin cache during the most recent frame.</summary>
    public uint SkinCacheVerticesLastFrame => _skinCache?.CachedVertexCountLastFrame ?? 0;
    internal Skinning.GpuSkinCache? SkinCache => _skinCache;
    private int _giFrameCount;
    private uint _lastGiAtlasWidth;
    private uint _lastGiAtlasHeight;
    private string? _customMainSource;
    private bool _initialized;
    private bool _shutdown;

    /// <summary>Gets the stable identifier used to register and diagnose this subsystem.</summary>
    public string Name => "Aibou.Rendering";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => 100;
    /// <summary>Gets the scene.</summary>
    public RenderScene Scene { get; }
    /// <summary>Gets the renderer configuration used to create frame resources and select rendering paths.</summary>
    public RendererOptions Options => _options;
    /// <summary>Gets the current output and render-space presentation.</summary>
    public RenderPresentation Presentation => new(_options.Width, _options.Height, _options.RenderWidth, _options.RenderHeight);
    /// <summary>Gets the RHI device.</summary>
    public IRhiDevice RhiDevice => _device;

    /// <summary>
    /// Gets the modular shader library managing shader assets, preprocessing, and pipeline permutation caches, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public ShaderLibrary? ShaderLibrary => _shaderLibrary;

    /// <summary>
    /// Gets the material template and instance registry, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public MaterialRegistry? Materials => _materialRegistry;

    /// <summary>Gets or sets the draw calls last frame.</summary>
    public int DrawCallsLastFrame { get; internal set; }
    /// <summary>Gets or sets the shadow draws last frame.</summary>
    public int ShadowDrawsLastFrame { get; internal set; }
    /// <summary>Gets or sets the draws dropped last frame.</summary>
    public int DrawsDroppedLastFrame { get; internal set; }
    /// <summary>Gets the number of content GPU upload tickets processed during the most recent frame.</summary>
    public int ContentUploadsLastFrame { get; private set; }
    private bool _warnedDrawOverflow;

    /// <summary>Number of skinned draws skipped because the frame's bone palette capacity was exhausted.</summary>
    public int SkinnedDrawsDroppedLastFrame => _bones?.SkinnedDrawsDroppedLastFrame ?? 0;
    /// <summary>Gets the render graph passes count.</summary>
    public int RenderGraphPassesCount => _renderGraph.PassCount;
    /// <summary>Gets the render graph passes.</summary>
    public IReadOnlyList<IRenderPass> RenderGraphPasses => _renderGraph.Passes;
    /// <summary>Gets the render graph barriers last frame.</summary>
    public int RenderGraphBarriersLastFrame => _renderGraph.LastFrameBarrierCount;
    /// <summary>Gets CPU timings for the latest frame and GPU timings for the most recently completed GPU frame.</summary>
    public ReadOnlySpan<RenderPassProfileEntry> LastPassProfiles => _renderGraph.LastPassProfiles;
    internal int GiParity { get; private set; }
    internal bool UpdateGiThisFrame { get; private set; }
    internal uint GiAtlasWidth => _lightingBuilder.GiAtlasWidth;
    internal uint GiAtlasHeight => _lightingBuilder.GiAtlasHeight;
    internal RayTracingSceneCache? RayTracingScene { get; private set; }
    internal GpuResourceUploader Uploader => _uploader;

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
        IRhiDevice device,
        IShaderCompiler? compiler = null,
        IContentManager? content = null,
        IDeformationProvider? deformationProvider = null,
        IShaderSourceProvider? shaderSourceOverride = null,
        IShaderGraphEmitter? graphEmitter = null)
    {
        options.Validate();
        _options = options;
        _device = device;
        _compiler = compiler;
        _graphEmitter = graphEmitter;
        _builtInShaderSources = graphEmitter is null ? null : BuiltInShaders.CreateSources(graphEmitter);
        _content = content;
        _deformationProvider = deformationProvider;
        int sceneCapacity = options.UseDefault3DPasses ? options.MaxSceneInstances : 1;
        Scene = new RenderScene(sceneCapacity);
        if (options.ScreenSpaceOutlineColor != Vector3.Zero)
            Scene.ScreenSpaceOutlineColor = options.ScreenSpaceOutlineColor;
        _renderGraph = new RenderGraph.RenderGraph(device);
        Scene.Camera.ViewportWidth = options.RenderWidth;
        Scene.Camera.ViewportHeight = options.RenderHeight;
        _uploader = new GpuResourceUploader(device, content);
        if (options.UseDefault3DPasses)
        {
            var bones = new BonePaletteAllocator(device, options.MaxSkinnedPalettesPerFrame);
            _bones = bones;
            _draws = new SceneDrawDispatcher(this, device, options, Scene, content, deformationProvider,
                _uploader, bones, System.Math.Max(256, options.MaxDrawsPerFrame));
        }

        if (_compiler is not null)
        {
            _shaderLibrary = new ShaderLibrary(_device, _compiler, shaderSourceOverride, _options.IncludeBuiltInShaders, _graphEmitter);
            _materialRegistry = new MaterialRegistry(_shaderLibrary, _content);
        }
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Built-in render pass ownership transfers to _renderGraph, which disposes them on shutdown.")]
    public void Initialize(IAibouServiceProvider services)
    {
        ObjectDisposedException.ThrowIf(_shutdown, this);
        if (_initialized) return;

        if (_options.UseDefault3DPasses)
        {
            using var recipe = new RenderPassRecipe();
            _uploader.Initialize();
            _bones!.Initialize();
            _draws!.Initialize();
            if (_options.EnableComputeSkinCache && _compiler is not null)
            {
                _skinCache = new Skinning.GpuSkinCache(_device, _compiler, _options.SkinCacheVertexCapacity);
                _skinCache.Initialize();
                if (_skinCache.IsEnabled)
                {
                    recipe.Add(new SkinCachePass());
                }
            }

            if (_options.EnableSky)
            {
                recipe.Add(new SkyIblBakePass());
            }
            recipe.Add(new ShadowMapPass(_options.ShadowMapSize));
            if (_options.MaxShadowedSpotLights > 0)
            {
                recipe.Add(new LocalShadowPass(_options));
            }
            recipe.Add(new ClusterLightCullPass(_options));
            if (_options.EnableProbeGi)
            {
                recipe.Add(new ReflectiveShadowMapPass(_options.RsmSize));
                recipe.Add(new ProbeGiUpdatePass(this));
            }
            if (_options.EnableHairShadow) recipe.Add(new HairShadowPass(_options));
            if (_options.EnableDepthPrePass) recipe.Add(new DepthPrePass(_options));
            bool rtActive = (_options.EnableRayTracedShadows || _options.EnableRayTracedReflections) &&
                _device.Capabilities.SupportsRayTracing &&
                _device is IRhiRayTracingCapability;
            recipe.Add(new MainGeometryPass(_options, enableHdrUav: rtActive));
            recipe.Add(new OutlinePass());
            if (_options.EnableSsao)
            {
                recipe.Add(new AmbientOcclusionPass(_options));
                recipe.Add(new AoBlurPass(_options));
            }
            recipe.Add(new IndirectCompositePass(_options));
            if ((_options.EnableRayTracedShadows || _options.EnableRayTracedReflections) &&
                _device.Capabilities.SupportsRayTracing &&
                _device is IRhiRayTracingCapability rtCap)
            {
                RayTracingScene = new RayTracingSceneCache(rtCap, _options.MaxSceneInstances);
                if (_options.EnableRayTracedShadows) recipe.Add(new RayTracedShadowsPass(_options));
                if (_options.EnableRayTracedReflections) recipe.Add(new RayTracedReflectionsPass(_options));
            }
            recipe.Add(new EdgeOutlinePass());
            recipe.Add(new TransparentForwardPass(_options));
            if (_options.EnableSsr) recipe.Add(new SsrPass(_options));
            if (_options.EnableTaa) recipe.Add(new TaaPass(_options));
            if (_options.EnableDepthOfField) recipe.Add(new DepthOfFieldPass(_options));
            if (_options.EnableMotionBlur) recipe.Add(new MotionBlurPass(_options));
            if (_options.EnableBloom) recipe.Add(new BloomPass(_options));
            if (_options.EnableRetroPost)
            {
                recipe.Add(new RetroPostPass(_options, Scene));
                recipe.Add(new RetroFeedbackHistoryPass(Scene));
            }
            recipe.Add(new CustomPostProcessPass(_options, Scene,
                PostProcessStage.BeforeTemporal, RhiFormat.R16G16B16A16_Float));
            recipe.Add(new CustomPostProcessPass(_options, Scene,
                PostProcessStage.BeforeTonemapping, RhiFormat.R16G16B16A16_Float));
            recipe.Add(new PostProcessPass(_options, _device.BackBufferFormat, Scene));
            recipe.Add(new CustomPostProcessPass(_options, Scene,
                PostProcessStage.AfterTonemapping, _device.BackBufferFormat));
            if (_options.UseFxaaPass) recipe.Add(new FxaaPass(_options, _device.BackBufferFormat));
            if (_options.UseInternalResolution && !_options.UseTemporalUpscaling)
            {
                var upscalePass = new IntegerUpscalePass(_device, "PostTarget",
                    _options.RenderWidth, _options.RenderHeight, _compiler,
                    stage: RenderPassStage.PostProcess, order: 10);
                recipe.Add(upscalePass);
            }
            _options.ApplyDefault3DRecipe(recipe);
            recipe.AddTo(_renderGraph);
        }
        else if (_options.ClearColor.HasValue)
        {
            _renderGraph.AddPass(new BackBufferClearPass(_options.ClearColor.Value));
        }

        // Discover externally registered custom passes (2D, voxel, or custom 3D passes)
        foreach (var customPass in services.GetServices<IRenderPass>())
        {
            _renderGraph.AddPass(customPass, ownsPass: false);
        }

        if (_options.UseDefault3DPasses)
        {
            foreach (var pass in _renderGraph.Passes) _draws!.AttachPass(pass);
            _customMainSource = null;
            _draws!.ConfigureMainOverride(null);
            foreach (var pass in _renderGraph.Passes)
                InitializeBuiltInPass(pass);
        }
        _initialized = true;
    }

    /// <summary>Resizes the surface to the specified pixel dimensions.</summary>
    public void Resize(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (width == _options.Width && height == _options.Height) return;

        _options.Width = width;
        _options.Height = height;
        Scene.Camera.ViewportWidth = _options.RenderWidth;
        Scene.Camera.ViewportHeight = _options.RenderHeight;
        _renderGraph.ClearTransientPool();
        foreach (var pass in _renderGraph.Passes)
        {
            if (pass is RetroPostPass retro) retro.ResetHistory();
            else if (pass is TaaPass taa) taa.ResetHistory();
        }
        _device.ResizeSwapChain(width, height);
        _lightingBuilder.IblDirty = true;
        _giFrameCount = 0;
    }

    /// <summary>
    /// Reloads modular shader variants and built-in post/lighting pipelines transactionally, preserving active pipelines if compilation fails.
    /// </summary>
    /// <param name="customMainHlslSource">Optional full HLSL source override for the main scene shader.</param>
    /// <param name="customPostHlslSource">Optional full HLSL source override for the post-process shader.</param>
    public void ReloadShaders(string? customMainHlslSource = null, string? customPostHlslSource = null)
    {
        // Validate user overrides before replacing any active pass pipeline.
        if (_options.UseDefault3DPasses && _compiler is not null)
        {
            if (customMainHlslSource is not null)
            {
                BuiltInShaderSources sources = _builtInShaderSources
                    ?? throw new InvalidOperationException("A graph emitter is required for built-in scene shader reloads.");
                _compiler.Compile(new ShaderCompileRequest("AibouMainVS", BuiltInShaders.SelectSource(_device, customMainHlslSource, () => sources.MainSceneWgsl), "MainVS", ShaderStage.Vertex));
                _compiler.Compile(new ShaderCompileRequest("AibouMainPS", BuiltInShaders.SelectSource(_device, customMainHlslSource, () => sources.MainSceneWgsl), "MainPS", ShaderStage.Pixel));
                _compiler.Compile(new ShaderCompileRequest("AibouShadowVS", BuiltInShaders.SelectSource(_device, customMainHlslSource, () => sources.ShadowCasterWgsl), "ShadowVS", ShaderStage.Vertex));
                _compiler.Compile(new ShaderCompileRequest("AibouRsmVS", BuiltInShaders.SelectSource(_device, customMainHlslSource, () => sources.RsmCasterWgsl), "RsmVS", ShaderStage.Vertex));
                _compiler.Compile(new ShaderCompileRequest("AibouRsmPS", BuiltInShaders.SelectSource(_device, customMainHlslSource, () => sources.RsmCasterWgsl), "RsmPS", ShaderStage.Pixel));
            }
            if (customPostHlslSource is not null)
            {
                _compiler.Compile(new ShaderCompileRequest("AibouPostVS", BuiltInShaders.SelectSource(_device, customPostHlslSource, BuiltInShaders.PostProcessWgsl), "PostVS", ShaderStage.Vertex));
                _compiler.Compile(new ShaderCompileRequest("AibouPostPS", BuiltInShaders.SelectSource(_device, customPostHlslSource, BuiltInShaders.PostProcessWgsl), "PostPS", ShaderStage.Pixel));
            }
        }

        if (customMainHlslSource is null && _shaderLibrary is not null)
        {
            if (!_shaderLibrary.Pipelines.Reload())
            {
                string summary = string.Join("; ", _shaderLibrary.Pipelines.LastReloadErrors);
                throw new InvalidOperationException($"Shader reload failed: {summary}");
            }
        }

        if (!_options.UseDefault3DPasses) return;
        _customMainSource = customMainHlslSource;
        _draws!.ConfigureMainOverride(customMainHlslSource);
        foreach (var pass in _renderGraph.Passes)
            InitializeBuiltInPass(pass, customPostHlslSource);

    }

    private void InitializeBuiltInPass(IRenderPass pass, string? customPostHlsl = null)
    {
        if (pass is IManagedPipelinePass pipelinePass)
            pipelinePass.Initialize(this, customPostHlsl);
        switch (pass)
        {
            case MainGeometryPass main: main.InitializeMainOverride(this, _customMainSource); break;
            case ShadowMapPass shadow: shadow.InitializeMainOverride(this, _customMainSource); break;
            case ReflectiveShadowMapPass rsm: rsm.InitializeMainOverride(this, _customMainSource); break;
        }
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
            return Task.FromResult(false);

        bool ok = _shaderLibrary.Pipelines.Reload();
        return Task.FromResult(ok);
    }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        if (!_initialized) return;
        DrawCallsLastFrame = 0;
        ShadowDrawsLastFrame = 0;
        DrawsDroppedLastFrame = 0;
        ContentUploadsLastFrame = 0;
        int frameSlot = (int)(context.FrameIndex % 3UL);
        _bones?.BeginFrame(frameSlot);
        _skinCache?.BeginFrame(frameSlot);
        _draws?.BeginFrame(frameSlot);

        if (_content is not null && _options.UseDefault3DPasses)
        {
            long start = Stopwatch.GetTimestamp();
            long bytes = 0;
            for (int i = 0; i < _options.MaxContentUploadsPerFrame; i++)
            {
                if (i > 0 && _options.ContentUploadTimeBudget > TimeSpan.Zero &&
                    Stopwatch.GetElapsedTime(start) >= _options.ContentUploadTimeBudget) break;
                if (_deferredUpload is not { } ticket && !_content.TryDequeueUpload(out ticket)) break;
                _deferredUpload = null;
                var handle = new AssetHandle<AibouMesh>(ticket.AssetId);
                if (ticket.Kind != AssetKind.Mesh || ticket.Version != _content.GetMeshVersion(handle) ||
                    !_content.TryGetMesh(handle, out var mesh) || mesh is null) continue;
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

        Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter || _options.EnableTaa);

        if (_options.UseDefault3DPasses)
        {
            _lightingBuilder.Build(Scene, _options, ref _lightingBlock);
            if (_lightingBuilder.GiAtlasWidth != _lastGiAtlasWidth || _lightingBuilder.GiAtlasHeight != _lastGiAtlasHeight)
            {
                _lastGiAtlasWidth = _lightingBuilder.GiAtlasWidth;
                _lastGiAtlasHeight = _lightingBuilder.GiAtlasHeight;
                _giFrameCount = 0;
            }
        }

        _device.BeginFrame();

        if (_options.UseDefault3DPasses)
        {
            _draws!.UploadClusterLightingBuffers();
            _draws.UploadLightingConstants();
            _draws.PrepareFrameObjects(Scene);
        }
        var cmd = _device.AcquireCommandList(RhiQueueType.Graphics);

        bool updateGi = _options.UseDefault3DPasses && _options.EnableProbeGi
            && (_giFrameCount == 0 || context.FrameIndex == 0
                || _options.RsmUpdateInterval <= 1
                || (context.FrameIndex % _options.RsmUpdateInterval) == 0);
        UpdateGiThisFrame = updateGi;
        if (updateGi && _giFrameCount > 0)
        {
            GiParity ^= 1;
        }

        _renderGraph.BeginFrame();
        var backBuffer = _device.GetBackBufferTexture();
        _renderGraph.ImportExternalTexture(
            "BackBuffer",
            backBuffer,
            _device.HasSwapChain ? RhiResourceState.Present : RhiResourceState.RenderTarget);

        _renderGraph.CompileAndExecute(cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds);

        _device.Submit(cmd);
        _device.EndFrame();
        _device.Present(vsync: _options.VSync);

        if (DrawsDroppedLastFrame > 0 && !_warnedDrawOverflow)
        {
            _warnedDrawOverflow = true;
            System.Diagnostics.Trace.TraceWarning(
                $"[Aibou.Rendering] Frame dropped {DrawsDroppedLastFrame} draw(s) after hitting RendererOptions.MaxDrawsPerFrame ({_options.MaxDrawsPerFrame}). Raise MaxDrawsPerFrame or cull/batch draws to avoid missing geometry.");
        }

        if (updateGi)
        {
            _giFrameCount++;
        }
    }

    /// <summary>
    /// Selects the eight strongest current or previous morph targets without allocating per object.
    /// </summary>
    /// <param name="block">The per-object record receiving selected indices and weights.</param>
    /// <param name="current">Current target weights.</param>
    /// <param name="previous">Previous target weights.</param>
    /// <param name="morph0">Legacy first-target weight when no weight span is provided.</param>
    /// <param name="targetCount">Number of morph targets stored in the mesh buffer.</param>
    internal static void SetMorphWeights(ref ObjectDataBlock block, ReadOnlySpan<float> current,
        ReadOnlySpan<float> previous, float morph0, uint targetCount)
    {
        ref float curr = ref Unsafe.As<Vector4, float>(ref block.MorphWeightsCurr0);
        ref float prev = ref Unsafe.As<Vector4, float>(ref block.MorphWeightsPrev0);
        ref uint selected = ref block.MorphIndices0.X;
        uint count = 0;
        for (uint target = 0; target < targetCount; target++)
        {
            float weight = target < (uint)current.Length ? current[(int)target] : (target == 0 ? morph0 : 0f);
            float oldWeight = target < (uint)previous.Length ? previous[(int)target] : weight;
            float strength = MathF.Max(MathF.Abs(weight), MathF.Abs(oldWeight));
            if (strength <= 1e-5f) continue;
            uint slot = 0;
            while (slot < count)
            {
                uint prior = Unsafe.Add(ref selected, (int)slot);
                float priorCurr = prior < (uint)current.Length ? current[(int)prior] : (prior == 0 ? morph0 : 0f);
                float priorPrev = prior < (uint)previous.Length ? previous[(int)prior] : priorCurr;
                if (strength > MathF.Max(MathF.Abs(priorCurr), MathF.Abs(priorPrev))) break;
                slot++;
            }
            if (slot >= 8) continue;
            if (count < 8) count++;
            for (uint j = count - 1; j > slot; j--)
                Unsafe.Add(ref selected, (int)j) = Unsafe.Add(ref selected, (int)(j - 1));
            Unsafe.Add(ref selected, (int)slot) = target;
        }
        block.ActiveMorphCount = count;
        for (int i = 0; i < (int)count; i++)
        {
            uint target = Unsafe.Add(ref selected, i);
            float weight = target < (uint)current.Length ? current[(int)target] : (target == 0 ? morph0 : 0f);
            Unsafe.Add(ref curr, i) = weight;
            Unsafe.Add(ref prev, i) = target < (uint)previous.Length ? previous[(int)target] : weight;
        }
    }

    /// <summary>Uploads a content texture to the GPU if necessary.</summary>
    public Sprites.SpriteTexture GetOrUploadTexture(AssetHandle<AibouTexture> handle, bool generateMips = false) =>
        _uploader.GetOrUploadTexture(handle, generateMips);

    internal void ExecuteSkinCache(IRhiCommandList cmd)
    {
        if (_skinCache is not null && _bones is not null)
            _skinCache.DispatchFrame(cmd, Scene, _content, _deformationProvider, _bones, _uploader);
    }

    /// <summary>Releases subsystem resources after the host stops ticking it.</summary>
    public void Shutdown()
    {
        if (_shutdown) return;
        _device.WaitIdle();
        _renderGraph.Dispose();
        RayTracingScene?.Dispose();
        RayTracingScene = null;
        _uploader.Dispose();
        _skinCache?.Dispose();
        _bones?.Dispose();
        _draws?.Dispose();
        _shaderLibrary?.Pipelines.Clear();
        _initialized = false;
        _shutdown = true;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => Shutdown();
}
