using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

public sealed class RendererSubsystem : IEngineSubsystem
{
    private const int MaxCachedMeshes = 512;
    private const int MaxBonesPerUpload = 512;
    private const int MaxSkinnedPalettesPerFrame = 256;
    private const uint NormalTextureBindingSlot = 4;
    private const uint MetalRoughTextureBindingSlot = 5;
    private const uint EmissiveTextureBindingSlot = 6;
    private const uint RampTextureBindingSlot = 7;
    private const uint IlmTextureBindingSlot = 8;
    private const uint SdfFaceTextureBindingSlot = 9;
    private const uint Custom0TextureBindingSlot = 10;

    private readonly RendererOptions _options;
    private readonly IRhiDevice _device;
    private readonly IShaderCompiler? _compiler;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly int _maxDrawsPerFrame;

    private readonly RenderGraph.RenderGraph _renderGraph;
    private IntegerUpscalePass? _integerUpscalePass;
    private readonly LightingFrameBuilder _lightingBuilder = new();
    private LightingConstantBlock _lightingBlock;
    private readonly Dictionary<uint, GpuMeshRecord> _meshCache = new();
    private readonly Dictionary<(uint Id, bool Mips, bool Srgb), RhiTextureHandle> _textureCache = new();
    private readonly Matrix4x4[] _identityBones = new Matrix4x4[MaxBonesPerUpload];
    private readonly TransparentDrawSortKey[] _transparentSortScratch;

    private ShaderLibrary? _shaderLibrary;
    private MaterialRegistry? _materialRegistry;
    private bool _useCustomMainOverride;

    private RhiPipelineHandle _shadowPipeline;
    private RhiPipelineHandle _rsmPipeline;
    private RhiPipelineHandle _mainPipeline;
    private RhiPipelineHandle _mainStencilPipeline;
    private RhiPipelineHandle _skyPipeline;
    private RhiPipelineHandle _iblBakePipeline;
    private RhiPipelineHandle _gtaoPipeline;
    private RhiPipelineHandle _aoBlurPipeline;
    private RhiPipelineHandle _compositeAddPipeline;
    private RhiPipelineHandle _compositeDebugPipeline;
    private RhiPipelineHandle _edgeOutlinePipeline;
    private RhiPipelineHandle _giUpdatePipeline;
    private RhiPipelineHandle _postPipeline;
    private RhiPipelineHandle _fxaaPipeline;
    private RhiPipelineHandle _bloomDownPipeline;
    private RhiPipelineHandle _bloomUpPipeline;
    private RhiPipelineHandle _retroPostPipeline;
    private bool _retroHistoryValid;

    // Triple-buffered upload buffers for per-draw FrameConstants, LightingConstants, and partitioned bone palettes (zero sync stalls, zero allocs)
    private readonly RhiBufferHandle[] _frameCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _lightingCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[3];
    private const ulong FrameCbStride = 1792; // 256-byte aligned >= sizeof(FrameConstantUploadBlock)
    private const ulong LightingCbStride = 768; // 256-byte aligned >= sizeof(LightingConstantBlock)
    private const ulong BonePaletteStrideBytes = (ulong)(MaxBonesPerUpload * 64);

    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];
    private RhiBufferHandle _zeroMorphDeltaBuffer;
    private int _frameDrawCursor;
    private int _frameSkinCursor;
    private readonly DeformationHandle[] _frameSkinHandles = new DeformationHandle[MaxSkinnedPalettesPerFrame];

    /// <summary>Number of distinct deformation palettes uploaded during the most recent frame.</summary>
    public int UniqueSkinnedPalettesLastFrame => _frameSkinCursor;
    private int _currentFrameSlot;
    private int _giFrameCount;
    private uint _lastGiAtlasWidth;
    private uint _lastGiAtlasHeight;
    private bool _initialized;

    public string Name => "Aibou.Rendering";
    public int ExecutionOrder => 100;
    public RenderScene Scene { get; }
    public RendererOptions Options => _options;
    public IRhiDevice RhiDevice => _device;

    /// <summary>
    /// Gets the modular shader library managing shader assets, preprocessing, and pipeline permutation caches, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public ShaderLibrary? ShaderLibrary => _shaderLibrary;

    /// <summary>
    /// Gets the material template and instance registry, or <see langword="null"/> when no shader compiler is configured.
    /// </summary>
    public MaterialRegistry? Materials => _materialRegistry;

    public int DrawCallsLastFrame { get; private set; }
    public int ShadowDrawsLastFrame { get; private set; }
    public int DrawsDroppedLastFrame { get; private set; }

    /// <summary>Number of skinned draws skipped because the frame's bone palette capacity was exhausted.</summary>
    public int SkinnedDrawsDroppedLastFrame { get; private set; }
    public int RenderGraphPassesCount => _renderGraph.PassCount;
    public IReadOnlyList<IRenderPass> RenderGraphPasses => _renderGraph.Passes;
    public int RenderGraphBarriersLastFrame => _renderGraph.LastFrameBarrierCount;
    internal int GiParity { get; private set; }
    internal uint GiAtlasWidth => _lightingBuilder.GiAtlasWidth;
    internal uint GiAtlasHeight => _lightingBuilder.GiAtlasHeight;

    public RendererSubsystem(
        RendererOptions options,
        IRhiDevice device,
        IShaderCompiler? compiler = null,
        IContentManager? content = null,
        IDeformationProvider? deformationProvider = null,
        IShaderSourceProvider? shaderSourceOverride = null)
    {
        _options = options;
        _device = device;
        _compiler = compiler ?? (device.BackendName == "WebGPU" ? new PrecompiledWgslShaderCompiler() : null);
        _content = content;
        _deformationProvider = deformationProvider;
        _maxDrawsPerFrame = System.Math.Max(256, options.MaxDrawsPerFrame);
        int sceneCapacity = options.UseDefault3DPasses ? options.MaxSceneInstances : 1;
        Scene = new RenderScene(sceneCapacity);
        if (options.ScreenSpaceOutlineColor != Vector3.Zero)
            Scene.ScreenSpaceOutlineColor = options.ScreenSpaceOutlineColor;
        _transparentSortScratch = new TransparentDrawSortKey[options.UseDefault3DPasses ? System.Math.Max(64, options.MaxSceneInstances) : 1];
        _renderGraph = new RenderGraph.RenderGraph(device);
        Scene.Camera.ViewportWidth = options.RenderWidth;
        Scene.Camera.ViewportHeight = options.RenderHeight;
        Array.Fill(_identityBones, Matrix4x4.Identity);

        if (_compiler is not null)
        {
            _shaderLibrary = new ShaderLibrary(_device, _compiler, shaderSourceOverride, _options.IncludeBuiltInShaders);
            _materialRegistry = new MaterialRegistry(_shaderLibrary);
        }
    }

    public void Initialize(IAibouServiceProvider services)
    {
        if (_initialized) return;

        if (_options.UseDefault3DPasses)
        {
            CompileBuiltInPipelines();
            _zeroMorphDeltaBuffer = _device.CreateBuffer(new RhiBufferDesc(
                16, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: 16, DebugName: "ZeroMorphDelta"));
            _device.UploadBufferData(_zeroMorphDeltaBuffer, new Vector4[1]);

            for (int i = 0; i < 3; i++)
            {
                _frameCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                    FrameCbStride * (ulong)_maxDrawsPerFrame,
                    RhiBufferUsage.Constant,
                    RhiHeapType.Upload,
                    DebugName: $"FrameCB_{i}"));

                _lightingCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                    LightingCbStride,
                    RhiBufferUsage.Constant,
                    RhiHeapType.Upload,
                    DebugName: $"LightingCB_{i}"));

                _currBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                    BonePaletteStrideBytes * MaxSkinnedPalettesPerFrame,
                    RhiBufferUsage.ShaderResource,
                    RhiHeapType.Upload,
                    StructureStrideBytes: 64,
                    DebugName: $"CurrBones_{i}"));

                _prevBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                    BonePaletteStrideBytes * MaxSkinnedPalettesPerFrame,
                    RhiBufferUsage.ShaderResource,
                    RhiHeapType.Upload,
                    StructureStrideBytes: 64,
                    DebugName: $"PrevBones_{i}"));

                _device.UploadBufferData<Matrix4x4>(_currBoneBuffers[i], _identityBones);
                _device.UploadBufferData<Matrix4x4>(_prevBoneBuffers[i], _identityBones);
            }

            if (_options.EnableSky)
            {
                _renderGraph.AddPass(new SkyIblBakePass());
            }
            _renderGraph.AddPass(new ShadowMapPass(_options.ShadowMapSize));
            if (_options.EnableProbeGi)
            {
                _renderGraph.AddPass(new ReflectiveShadowMapPass(_options.RsmSize));
                _renderGraph.AddPass(new ProbeGiUpdatePass(this));
            }
            if (_options.EnableHairShadow) _renderGraph.AddPass(new HairShadowPass(_options));
            if (_options.EnableDepthPrePass) _renderGraph.AddPass(new DepthPrePass(_options));
            _renderGraph.AddPass(new MainGeometryPass(_options));
            _renderGraph.AddPass(new OutlinePass());
            if (_options.EnableSsao)
            {
                _renderGraph.AddPass(new AmbientOcclusionPass(_options));
                _renderGraph.AddPass(new AoBlurPass(_options));
            }
            _renderGraph.AddPass(new IndirectCompositePass(_options));
            _renderGraph.AddPass(new EdgeOutlinePass());
            _renderGraph.AddPass(new TransparentForwardPass(_options));
            if (_options.EnableBloom) _renderGraph.AddPass(new BloomPass(_options));
            if (_options.EnableRetroPost)
            {
                _renderGraph.AddPass(new RetroPostPass(_options, Scene));
                _renderGraph.AddPass(new RetroFeedbackHistoryPass(Scene));
            }
            _renderGraph.AddPass(new PostProcessPass(_options, _device.BackBufferFormat));
            if (_options.EnableFxaa) _renderGraph.AddPass(new FxaaPass(_options, _device.BackBufferFormat));
            if (_options.UseInternalResolution)
            {
                _integerUpscalePass = new IntegerUpscalePass(_device, "PostTarget",
                    _options.RenderWidth, _options.RenderHeight, _compiler,
                    stage: RenderPassStage.PostProcess, order: 10);
                _renderGraph.AddPass(_integerUpscalePass);
            }
        }
        else if (_options.ClearColor.HasValue)
        {
            _renderGraph.AddPass(new BackBufferClearPass(_options.ClearColor.Value));
        }

        // Discover externally registered custom passes (2D, voxel, or custom 3D passes)
        foreach (var customPass in services.GetServices<IRenderPass>())
        {
            _renderGraph.AddPass(customPass);
        }

        _initialized = true;
    }

    public void Resize(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (width == _options.Width && height == _options.Height) return;

        _options.Width = width;
        _options.Height = height;
        Scene.Camera.ViewportWidth = _options.RenderWidth;
        Scene.Camera.ViewportHeight = _options.RenderHeight;
        _renderGraph.ClearTransientPool();
        _retroHistoryValid = false;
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
        if (customMainHlslSource is null && _shaderLibrary is not null)
        {
            if (!_shaderLibrary.Pipelines.Reload())
            {
                string summary = string.Join("; ", _shaderLibrary.Pipelines.LastReloadErrors);
                throw new InvalidOperationException($"Shader reload failed: {summary}");
            }
        }

        var oldShadow = _shadowPipeline;
        var oldRsm = _rsmPipeline;
        var oldMain = _mainPipeline;
        var oldMainStencil = _mainStencilPipeline;
        var oldSky = _skyPipeline;
        var oldIbl = _iblBakePipeline;
        var oldGtao = _gtaoPipeline;
        var oldAoBlur = _aoBlurPipeline;
        var oldCompAdd = _compositeAddPipeline;
        var oldCompDbg = _compositeDebugPipeline;
        var oldEdge = _edgeOutlinePipeline;
        var oldGi = _giUpdatePipeline;
        var oldPost = _postPipeline;
        var oldFxaa = _fxaaPipeline;
        var oldBloomDown = _bloomDownPipeline;
        var oldBloomUp = _bloomUpPipeline;
        var oldRetroPost = _retroPostPipeline;

        CompileBuiltInPipelines(customMainHlslSource, customPostHlslSource);

        if (oldShadow.IsValid) _device.DestroyPipeline(oldShadow);
        if (oldRsm.IsValid) _device.DestroyPipeline(oldRsm);
        if (oldMain.IsValid) _device.DestroyPipeline(oldMain);
        if (oldMainStencil.IsValid) _device.DestroyPipeline(oldMainStencil);
        if (oldEdge.IsValid) _device.DestroyPipeline(oldEdge);
        _edgeOutlinePipeline = RhiPipelineHandle.Invalid;
        if (oldSky.IsValid) _device.DestroyPipeline(oldSky);
        if (oldIbl.IsValid) _device.DestroyPipeline(oldIbl);
        if (oldGtao.IsValid) _device.DestroyPipeline(oldGtao);
        if (oldAoBlur.IsValid) _device.DestroyPipeline(oldAoBlur);
        if (oldCompAdd.IsValid) _device.DestroyPipeline(oldCompAdd);
        if (oldCompDbg.IsValid) _device.DestroyPipeline(oldCompDbg);
        if (oldGi.IsValid) _device.DestroyPipeline(oldGi);
        if (oldPost.IsValid) _device.DestroyPipeline(oldPost);
        if (oldFxaa.IsValid) _device.DestroyPipeline(oldFxaa);
        if (oldBloomDown.IsValid) _device.DestroyPipeline(oldBloomDown);
        if (oldBloomUp.IsValid) _device.DestroyPipeline(oldBloomUp);
        if (oldRetroPost.IsValid) _device.DestroyPipeline(oldRetroPost);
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

    private void CompileBuiltInPipelines(string? customMainHlsl = null, string? customPostHlsl = null)
    {
        string lightingSrc = _shaderLibrary is not null && _shaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.LightingHlslPath, out string resolvedLighting)
            ? resolvedLighting
            : BuiltInShaders.LightingHlsl;
        string postSrc = customPostHlsl
            ?? (_shaderLibrary is not null && _shaderLibrary.SourceProvider.TryReadSource(BuiltInShaders.PostProcessHlslPath, out string resolvedPost)
                ? resolvedPost
                : BuiltInShaders.PostProcessHlsl);
        var vertexLayout = new RhiVertexElement[]
        {
            new("POSITION", 0, RhiVertexFormat.Float3, 0, Location: 0),
            new("NORMAL", 0, RhiVertexFormat.Float3, 12, Location: 1),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 24, Location: 2),
            new("TANGENT", 0, RhiVertexFormat.Float4, 32, Location: 3),
            new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48, Location: 4),
            new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64, Location: 5),
            new("COLOR", 0, RhiVertexFormat.Float4, 80, Location: 6),
            new("TEXCOORD", 1, RhiVertexFormat.Float2, 96, Location: 7)
        };

        if (_compiler is null)
            throw new InvalidOperationException("IShaderCompiler is required when UseDefault3DPasses is enabled.");

        _useCustomMainOverride = customMainHlsl is not null;

        if (_useCustomMainOverride)
        {
            var mainVs = _compiler.Compile(new ShaderCompileRequest("AibouMainVS", customMainHlsl!, "MainVS", ShaderStage.Vertex));
            var mainPs = _compiler.Compile(new ShaderCompileRequest("AibouMainPS", customMainHlsl!, "MainPS", ShaderStage.Pixel));
            var shadowVs = _compiler.Compile(new ShaderCompileRequest("AibouShadowVS", customMainHlsl!, "ShadowVS", ShaderStage.Vertex));
            var rsmVs = _compiler.Compile(new ShaderCompileRequest("AibouRsmVS", customMainHlsl!, "RsmVS", ShaderStage.Vertex));
            var rsmPs = _compiler.Compile(new ShaderCompileRequest("AibouRsmPS", customMainHlsl!, "RsmPS", ShaderStage.Pixel));

            RhiFormat[] mainFormats =
            [
                RhiFormat.R16G16B16A16_Float,
                RhiFormat.R16G16_Float,
                RhiFormat.R16G16B16A16_Float,
                RhiFormat.R16G16B16A16_Float
            ];

            _mainPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = mainVs.Bytecode,
                PixelShaderBytecode = mainPs.Bytecode,
                VertexLayout = vertexLayout,
                VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
                ColorTargetFormats = mainFormats,
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                CullMode = RhiCullMode.None,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                Stencil = RhiStencilDesc.Disabled,
                BindingModel = RhiBindingModel.Main,
                VertexEntryPoint = "MainVS",
                PixelEntryPoint = "MainPS",
                DebugName = "MainPbrMToonPSO"
            });

            _mainStencilPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = mainVs.Bytecode,
                PixelShaderBytecode = mainPs.Bytecode,
                VertexLayout = vertexLayout,
                VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
                ColorTargetFormats = mainFormats,
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                CullMode = RhiCullMode.None,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                Stencil = new RhiStencilDesc
                {
                    Enabled = true,
                    ReadMask = 0xFF,
                    WriteMask = 0x00,
                    Compare = RhiCompareFunc.Equal,
                    PassOp = RhiStencilOp.Keep,
                    FailOp = RhiStencilOp.Keep,
                    DepthFailOp = RhiStencilOp.Keep
                },
                BindingModel = RhiBindingModel.Main,
                VertexEntryPoint = "MainVS",
                PixelEntryPoint = "MainPS",
                DebugName = "MainPbrMToonStencilPSO"
            });

            _shadowPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = shadowVs.Bytecode,
                PixelShaderBytecode = ReadOnlyMemory<byte>.Empty,
                VertexLayout = vertexLayout,
                VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
                ColorTargetFormats = [],
                DepthTargetFormat = RhiFormat.D32_Float,
                CullMode = RhiCullMode.None,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                BindingModel = RhiBindingModel.Main,
                VertexEntryPoint = "ShadowVS",
                PixelEntryPoint = string.Empty,
                DebugName = "ShadowDepthPSO"
            });

            _rsmPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = rsmVs.Bytecode,
                PixelShaderBytecode = rsmPs.Bytecode,
                VertexLayout = vertexLayout,
                VertexStrideBytes = (uint)Unsafe.SizeOf<AibouVertex>(),
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm, RhiFormat.R8G8B8A8_UNorm, RhiFormat.R16G16B16A16_Float],
                DepthTargetFormat = RhiFormat.D32_Float,
                CullMode = RhiCullMode.None,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                BindingModel = RhiBindingModel.Main,
                VertexEntryPoint = "RsmVS",
                PixelEntryPoint = "RsmPS",
                DebugName = "ReflectiveShadowMapPSO"
            });
        }
        else if (_shaderLibrary is not null)
        {
            _mainPipeline = RhiPipelineHandle.Invalid;
            _mainStencilPipeline = RhiPipelineHandle.Invalid;
            _shadowPipeline = RhiPipelineHandle.Invalid;
            _rsmPipeline = RhiPipelineHandle.Invalid;

            // Warm up default Standard PBR forward + shadow pipelines before lighting and post-process
            ShaderAsset? std = _shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
            if (std is not null)
            {
                var defaultState = RenderStateKey.Create(RhiCullMode.None, RhiBlendMode.Opaque, RhiDepthMode.ReadWriteLessEqual);
                ReadOnlySpan<PipelineVariantKey> warmupKeys =
                [
                    new PipelineVariantKey(std.Id, ShaderPassId.ForwardMain, PipelineVariantCache.TargetLayoutForwardMain, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr)),
                    new PipelineVariantKey(std.Id, ShaderPassId.ShadowCaster, PipelineVariantCache.TargetLayoutShadowCaster, defaultState, new ShaderPermutationKey(ShaderFeatureFlags.None, ShadingModelId.Pbr))
                ];
                _shaderLibrary.Pipelines.Warmup(warmupKeys);
            }
        }

        var lightingVs = _compiler.Compile(new ShaderCompileRequest("AibouLightingVS", lightingSrc, "LightingVS", ShaderStage.Vertex));
        var skyPs = _compiler.Compile(new ShaderCompileRequest("AibouSkyPS", lightingSrc, "SkyPS", ShaderStage.Pixel));
        var iblPs = _compiler.Compile(new ShaderCompileRequest("AibouIblBakePS", lightingSrc, "IblBakePS", ShaderStage.Pixel));
        var gtaoPs = _compiler.Compile(new ShaderCompileRequest("AibouGtaoPS", lightingSrc, "GtaoPS", ShaderStage.Pixel));
        var aoBlurPs = _compiler.Compile(new ShaderCompileRequest("AibouAoBlurPS", lightingSrc, "AoBlurPS", ShaderStage.Pixel));
        var compositePs = _compiler.Compile(new ShaderCompileRequest("AibouCompositePS", lightingSrc, "CompositePS", ShaderStage.Pixel));
        var giUpdatePs = _compiler.Compile(new ShaderCompileRequest("AibouGiUpdatePS", lightingSrc, "GiUpdatePS", ShaderStage.Pixel));

        var postVs = _compiler.Compile(new ShaderCompileRequest("AibouPostVS", postSrc, "PostVS", ShaderStage.Vertex));
        var postPs = _compiler.Compile(new ShaderCompileRequest("AibouPostPS", postSrc, "PostPS", ShaderStage.Pixel));

        _skyPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = skyPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
            DepthMode = RhiDepthMode.ReadOnlyLessEqual,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "SkyPS",
            DebugName = "PhysicalSkyPSO"
        });

        _iblBakePipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = iblPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "IblBakePS",
            DebugName = "IblBakePSO"
        });

        _gtaoPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = gtaoPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "GtaoPS",
            DebugName = "GtaoPSO"
        });

        _aoBlurPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = aoBlurPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "AoBlurPS",
            DebugName = "AoBlurPSO"
        });

        _compositeAddPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = compositePs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Additive,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "CompositePS",
            DebugName = "IndirectCompositeAddPSO"
        });

        _compositeDebugPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = compositePs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BlendMode = RhiBlendMode.Opaque,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "CompositePS",
            DebugName = "IndirectCompositeDebugPSO"
        });

        _giUpdatePipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = lightingVs.Bytecode,
            PixelShaderBytecode = giUpdatePs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "LightingVS",
            PixelEntryPoint = "GiUpdatePS",
            DebugName = "ProbeGiUpdatePSO"
        });

        if (_options.EnableBloom)
        {
            string bloomSource = _shaderLibrary!.SourceProvider.TryReadSource("Hlsl/Passes/Bloom.hlsl", out string bloomHlsl)
                ? bloomHlsl : throw new InvalidOperationException("The generated Bloom shader is missing.");
            var bloomVs = _compiler.Compile(new ShaderCompileRequest("AibouBloomVS", bloomSource, "BloomVS", ShaderStage.Vertex));
            var bloomPs = _compiler.Compile(new ShaderCompileRequest("AibouBloomPS", bloomSource, "BloomPS", ShaderStage.Pixel));
            var bloomDesc = new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = bloomVs.Bytecode,
                PixelShaderBytecode = bloomPs.Bytecode,
                VertexLayout = [],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None,
                BindingModel = RhiBindingModel.Post,
                VertexEntryPoint = "BloomVS",
                PixelEntryPoint = "BloomPS",
                DebugName = "BloomDownsamplePSO"
            };
            _bloomDownPipeline = _device.CreateGraphicsPipeline(bloomDesc);
            _bloomUpPipeline = _device.CreateGraphicsPipeline(bloomDesc with
            {
                BlendMode = RhiBlendMode.Additive, DebugName = "BloomUpsamplePSO"
            });
        }

        if (_options.EnableRetroPost)
        {
            string retroSource = _shaderLibrary!.SourceProvider.TryReadSource("Hlsl/Passes/RetroPost.hlsl", out string retroHlsl)
                ? retroHlsl : throw new InvalidOperationException("The generated RetroPost shader is missing.");
            var retroVs = _compiler.Compile(new ShaderCompileRequest("AibouRetroPostVS", retroSource, "RetroVS", ShaderStage.Vertex));
            var retroPs = _compiler.Compile(new ShaderCompileRequest("AibouRetroPostPS", retroSource, "RetroPS", ShaderStage.Pixel));
            _retroPostPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = retroVs.Bytecode,
                PixelShaderBytecode = retroPs.Bytecode,
                VertexLayout = [],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None,
                BindingModel = RhiBindingModel.Post,
                VertexEntryPoint = "RetroVS",
                PixelEntryPoint = "RetroPS",
                DebugName = "RetroPostPSO"
            });
        }

        _postPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = postVs.Bytecode,
            PixelShaderBytecode = postPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [_options.EnableFxaa ? RhiFormat.R8G8B8A8_UNorm : _device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "PostVS",
            PixelEntryPoint = "PostPS",
            DebugName = "PostProcessAcesPSO"
        });
        if (_options.EnableFxaa)
        {
            string fxaaSource = _shaderLibrary!.SourceProvider.TryReadSource("Hlsl/Passes/Fxaa.hlsl", out string fxaaHlsl)
                ? fxaaHlsl : throw new InvalidOperationException("The generated FXAA shader is missing.");
            var fxaaVs = _compiler.Compile(new ShaderCompileRequest("AibouFxaaVS", fxaaSource, "FxaaVS", ShaderStage.Vertex));
            var fxaaPs = _compiler.Compile(new ShaderCompileRequest("AibouFxaaPS", fxaaSource, "FxaaPS", ShaderStage.Pixel));
            _fxaaPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = fxaaVs.Bytecode,
                PixelShaderBytecode = fxaaPs.Bytecode,
                VertexLayout = [],
                ColorTargetFormats = [_device.BackBufferFormat],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None,
                BindingModel = RhiBindingModel.Post,
                VertexEntryPoint = "FxaaVS",
                PixelEntryPoint = "FxaaPS",
                DebugName = "LdrFxaaPSO"
            });
        }
    }

    private ulong GetBonePaletteOffset(DeformationHandle handle, in DeformationFrameData data)
    {
        for (int i = 0; i < _frameSkinCursor; i++)
            if (_frameSkinHandles[i] == handle)
                return (ulong)i * BonePaletteStrideBytes;

        if (_frameSkinCursor >= MaxSkinnedPalettesPerFrame)
            return ulong.MaxValue;

        int slot = _frameSkinCursor++;
        _frameSkinHandles[slot] = handle;
        ulong offset = (ulong)slot * BonePaletteStrideBytes;
        int count = System.Math.Min(data.CurrentBoneMatrices.Length, MaxBonesPerUpload);
        _device.UploadBufferData(_currBoneBuffers[_currentFrameSlot], data.CurrentBoneMatrices[..count], offset);
        _device.UploadBufferData(_prevBoneBuffers[_currentFrameSlot], data.PreviousBoneMatrices[..count], offset);
        return offset;
    }

    public void Tick(FrameContext context)
    {
        if (!_initialized) return;
        DrawCallsLastFrame = 0;
        ShadowDrawsLastFrame = 0;
        DrawsDroppedLastFrame = 0;
        SkinnedDrawsDroppedLastFrame = 0;
        _frameDrawCursor = 0;
        _frameSkinCursor = 0;
        _currentFrameSlot = (int)(context.FrameIndex % 3UL);

        // Drain any newly loaded meshes from ContentManager upload queue (bounded per frame)
        if (_content is not null)
        {
            int uploadsThisFrame = 0;
            while (uploadsThisFrame < 4 && _content.TryDequeueUpload(out var ticket))
            {
                if (ticket.AssetKind == "Mesh" && _content.TryGetMesh(new AssetHandle<AibouMesh>(ticket.AssetId), out var mesh) && mesh is not null)
                {
                    EnsureMeshUploaded(ticket.AssetId, mesh);
                    uploadsThisFrame++;
                }
            }
        }

        Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter);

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
            UploadLightingConstants();
        }
        var cmd = _device.AcquireCommandList(RhiQueueType.Graphics);

        _renderGraph.BeginFrame();
        var backBuffer = _device.GetBackBufferTexture();
        _renderGraph.ImportExternalTexture(
            "BackBuffer",
            backBuffer,
            _device.HasSwapChain ? RhiResourceState.Present : RhiResourceState.RenderTarget);

        _renderGraph.CompileAndExecute(cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds);

        _device.Submit(cmd);
        _device.EndFrame();
        _device.Present(vsync: _device.HasSwapChain);

        if (_options.UseDefault3DPasses && _options.EnableProbeGi)
        {
            GiParity ^= 1;
            _giFrameCount++;
        }
    }

    private void UploadLightingConstants()
    {
        var cb = _lightingCbSlots[_currentFrameSlot];
        if (!cb.IsValid) return;
        _device.UploadBufferData(cb, MemoryMarshal.CreateReadOnlySpan(ref _lightingBlock, 1));
    }

    private bool EnsureMeshUploaded(uint meshId, AibouMesh mesh)
    {
        if (_meshCache.TryGetValue(meshId, out var existing) && existing.Uploaded)
            return true;

        var vb = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Vertices.Length * Unsafe.SizeOf<AibouVertex>()),
            RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"VB_{mesh.Name}"));
        _device.UploadBufferData<AibouVertex>(vb, mesh.Vertices);

        var ib = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Indices.Length * sizeof(uint)),
            RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"IB_{mesh.Name}"));
        _device.UploadBufferData<uint>(ib, mesh.Indices);

        uint morphTargetCount = (uint)mesh.MorphTargets.Length;
        RhiBufferHandle morphBuffer = _zeroMorphDeltaBuffer;
        if (morphTargetCount > 0 && mesh.Vertices.Length > 0)
        {
            Vector4[] deltas = MorphDeltaBufferBuilder.Pack(mesh);
            morphBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(deltas.Length * Unsafe.SizeOf<Vector4>()),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: 16, DebugName: $"Morph_{mesh.Name}"));
            _device.UploadBufferData(morphBuffer, deltas);
        }
        RhiBufferHandle normalBuffer = _zeroMorphDeltaBuffer;
        if (mesh.Vertices.Length > 0)
        {
            Vector3[] normals = GeometryPreprocessor.ComputeSmoothedNormals(mesh);
            var packedNormals = new Vector4[normals.Length];
            for (int i = 0; i < normals.Length; i++)
                packedNormals[i] = new Vector4(normals[i], 0f);
            normalBuffer = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(packedNormals.Length * Unsafe.SizeOf<Vector4>()),
                RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst,
                RhiHeapType.Default, StructureStrideBytes: 16, DebugName: $"OutlineNormals_{mesh.Name}"));
            _device.UploadBufferData(normalBuffer, packedNormals);
        }
        _meshCache[meshId] = new GpuMeshRecord
        {
            VertexBuffer = vb,
            IndexBuffer = ib,
            MorphDeltaBuffer = morphBuffer,
            SmoothedNormalBuffer = normalBuffer,
            MorphTargetCount = morphTargetCount,
            MorphVertexCount = (uint)mesh.Vertices.Length,
            VertexCount = (uint)mesh.Vertices.Length,
            IndexCount = (uint)mesh.Indices.Length,
            Uploaded = true
        };
        return true;
    }

    /// <summary>
    /// Selects the eight strongest current or previous morph targets without allocating per draw.
    /// </summary>
    /// <param name="block">The per-draw constants receiving selected indices and weights.</param>
    /// <param name="current">Current target weights.</param>
    /// <param name="previous">Previous target weights.</param>
    /// <param name="morph0">Legacy first-target weight when no weight span is provided.</param>
    /// <param name="targetCount">Number of morph targets stored in the mesh buffer.</param>
    internal static void SetMorphWeights(ref FrameConstantUploadBlock block, ReadOnlySpan<float> current,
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

    private void SetNprFrameConstants(ref FrameConstantUploadBlock block,
        in RenderInstance inst, AibouMesh mesh, MaterialInstance? material, RhiViewport viewport = default)
    {
        block.Frame.ScreenParams = new Vector4(1f / _options.RenderWidth, 1f / _options.RenderHeight,
            _options.RenderWidth, _options.RenderHeight);
        block.VertexSnapResolution = new Vector4(Scene.VertexSnapResolution, 0f, 0f);
        block.ViewportRect = viewport.Width > 0f && viewport.Height > 0f
            ? new Vector4(viewport.X, viewport.Y, viewport.Width, viewport.Height)
            : new Vector4(0f, 0f, _options.RenderWidth, _options.RenderHeight);
        Vector3 faceLight = inst.FaceLightDirectionOverride;
        block.FaceLightDirection = faceLight.LengthSquared() > 1e-8f
            ? new Vector4(Vector3.Normalize(faceLight), 0f) : Vector4.Zero;
        block.DepthRimParams = material is not null
            ? new Vector4(material.DepthRimWidth, material.DepthRimThreshold,
                material.HairShadowOffset, material.HairShadowStrength)
            : Vector4.Zero;
        block.HairOverlayParams = material is not null
            ? new Vector4(material.MaxHairShadowDistance > 0f ? material.MaxHairShadowDistance : 0.15f,
                material.ThroughHairAlpha, material.EyeOcclusionBias, 0f)
            : new Vector4(0.15f, 0.5f, 0.015f, 0f);
        block.FogParams = new Vector4(Scene.FogStart, Scene.FogEnd, 0f, 0f);
        block.FogColor = new Vector4(Scene.FogColor, 0f);
        Vector3 forward = inst.HeadForward == Vector3.Zero
            ? Vector3.TransformNormal(Vector3.UnitZ, inst.WorldMatrix) : inst.HeadForward;
        Vector3 right = inst.HeadRight == Vector3.Zero
            ? Vector3.TransformNormal(Vector3.UnitX, inst.WorldMatrix) : inst.HeadRight;
        if (inst.HeadForward == Vector3.Zero && mesh.HeadBoneIndex >= 0 &&
            inst.Deformation.IsValid && _deformationProvider is not null &&
            _deformationProvider.TryGetDeformation(inst.Deformation, out var deformation) &&
            mesh.HeadBoneIndex < deformation.CurrentBoneMatrices.Length)
        {
            Matrix4x4 headWorld = deformation.CurrentBoneMatrices[mesh.HeadBoneIndex] * inst.WorldMatrix;
            forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, headWorld));
            if (inst.HeadRight == Vector3.Zero)
                right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, headWorld));
        }
        block.HeadForward = new Vector4(forward, 0f);
        block.HeadRight = new Vector4(right, 0f);
        if (material is null) return;
        block.HairSpecColor = new Vector4(material.HairSpecColor, material.OutlineLightingMix);
        block.OutlineColor = material.OutlineColor is Vector3 ink
            ? new Vector4(ink, 1f) : Vector4.Zero;
    }

    /// <summary>
    /// Ensures a CPU texture loaded through <see cref="IContentManager"/> is uploaded to the GPU and returns a <see cref="Sprites.SpriteTexture"/> descriptor.
    /// </summary>
    /// <param name="handle">The content texture asset handle.</param>
    /// <param name="generateMips">Whether to generate mips; sprite atlases default to level zero only.</param>
    /// <returns>A valid <see cref="Sprites.SpriteTexture"/> if the texture exists; otherwise <see cref="Sprites.SpriteTexture.Invalid"/>.</returns>
    public Sprites.SpriteTexture GetOrUploadTexture(AssetHandle<AibouTexture> handle, bool generateMips = false)
    {
        RhiTextureHandle gpuTex = EnsureTextureUploaded(handle, generateMips);
        if (!gpuTex.IsValid || _content is null) return Sprites.SpriteTexture.Invalid;
        if (_content.TryGetTexture(handle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            return new Sprites.SpriteTexture(gpuTex, cpuTex.Width, cpuTex.Height);
        }
        return Sprites.SpriteTexture.Invalid;
    }

    private RhiTextureHandle EnsureTextureUploaded(AssetHandle<AibouTexture> texHandle, bool generateMips = true, bool colorTexture = true)
    {
        if (!texHandle.IsValid || _content is null) return RhiTextureHandle.Invalid;
        if (_content.TryGetTexture(texHandle, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
        {
            bool mips = generateMips && cpuTex.GenerateMips;
            bool srgb = colorTexture && cpuTex.IsSrgb;
            var cacheKey = (texHandle.Id, mips, srgb);
            if (_textureCache.TryGetValue(cacheKey, out var gpuTex))
                return gpuTex;
            uint mipLevels = mips ? (uint)(System.Numerics.BitOperations.Log2(System.Math.Max(cpuTex.Width, cpuTex.Height)) + 1) : 1u;
            gpuTex = _device.CreateTexture(new RhiTextureDesc(
                cpuTex.Width, cpuTex.Height,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
                MipLevels: mipLevels,
                DebugName: cpuTex.Name));
            ReadOnlySpan<byte> pixels = cpuTex.RgbaPixels;
            uint width = cpuTex.Width;
            uint height = cpuTex.Height;
            RetroTexturePolicy retroPolicy = (_content as ContentManager)?.RetroTexturePolicy ?? RetroTexturePolicy.None;
            bool preserveCoverage = cpuTex.PreserveAlphaCoverage && cpuTex.AlphaCoverageCutoff > 0f &&
                cpuTex.AlphaCoverageCutoff <= 1f && HasNonOpaqueAlpha(pixels);
            float cutoff = cpuTex.AlphaCoverageCutoff * 255f;
            float baseCoverage = preserveCoverage ? AlphaCoverage(pixels, cutoff, 1f) : 0f;
            for (uint mip = 0; mip < mipLevels; mip++)
            {
                _device.UploadTextureMip(gpuTex, pixels, width, height, mip);
                if (mip + 1 == mipLevels) break;
                uint nextWidth = System.Math.Max(width >> 1, 1u);
                uint nextHeight = System.Math.Max(height >> 1, 1u);
                byte[] next = new byte[checked((int)(nextWidth * nextHeight * 4))];
                for (uint y = 0; y < nextHeight; y++)
                {
                    for (uint x = 0; x < nextWidth; x++)
                    {
                        for (int channel = 0; channel < 4; channel++)
                        {
                            float sum = 0f;
                            for (uint dy = 0; dy < 2; dy++)
                                for (uint dx = 0; dx < 2; dx++)
                                {
                                    uint sx = System.Math.Min(x * 2 + dx, width - 1);
                                    uint sy = System.Math.Min(y * 2 + dy, height - 1);
                                    byte sample = pixels[checked((int)((sy * width + sx) * 4 + (uint)channel))];
                                    sum += srgb && channel < 3 ? SrgbToLinear(sample) : sample;
                                }
                            next[checked((int)((y * nextWidth + x) * 4 + (uint)channel))] =
                                srgb && channel < 3 ? LinearToSrgb(sum * 0.25f) : (byte)((sum + 2f) * 0.25f);
                        }
                    }
                }
                if (preserveCoverage)
                    PreserveMipAlphaCoverage(next, cutoff, baseCoverage);
                if (retroPolicy != RetroTexturePolicy.None)
                    RetroTextureQuantizer.QuantizeRgb555(next, (int)nextWidth,
                        retroPolicy == RetroTexturePolicy.Rgb555Dithered,
                        retroPolicy is RetroTexturePolicy.Rgb555Stp1BitAlpha or RetroTexturePolicy.Rgb555Stp1BitAlphaNoMips);
                pixels = next;
                width = nextWidth;
                height = nextHeight;
            }
            _textureCache[cacheKey] = gpuTex;
            return gpuTex;
        }
        return RhiTextureHandle.Invalid;
    }

    private static float SrgbToLinear(byte value)
    {
        float c = value / 255f;
        return c <= 0.04045f ? c / 12.92f : System.MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    private static byte LinearToSrgb(float value)
    {
        float c = value <= 0.0031308f ? value * 12.92f : 1.055f * System.MathF.Pow(value, 1f / 2.4f) - 0.055f;
        return (byte)System.Math.Clamp((int)System.MathF.Round(c * 255f), 0, 255);
    }

    private static bool HasNonOpaqueAlpha(ReadOnlySpan<byte> pixels)
    {
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) return true;
        return false;
    }

    private static float AlphaCoverage(ReadOnlySpan<byte> pixels, float cutoff, float scale)
    {
        int covered = 0;
        for (int i = 3; i < pixels.Length; i += 4)
            if (System.MathF.Min(255f, pixels[i] * scale) >= cutoff) covered++;
        return (float)covered / (pixels.Length / 4);
    }

    private static void PreserveMipAlphaCoverage(Span<byte> pixels, float cutoff, float target)
    {
        float low = 0.5f;
        float high = 4f;
        for (int i = 0; i < 8; i++)
        {
            float mid = (low + high) * 0.5f;
            if (AlphaCoverage(pixels, cutoff, mid) < target) low = mid;
            else high = mid;
        }
        float lowCoverage = AlphaCoverage(pixels, cutoff, low);
        float highCoverage = AlphaCoverage(pixels, cutoff, high);
        float scale = target > 0f && lowCoverage == 0f && highCoverage > 0f ||
            System.MathF.Abs(highCoverage - target) <= System.MathF.Abs(lowCoverage - target) ? high : low;
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = (byte)System.Math.Clamp((int)System.MathF.Round(pixels[i] * scale), 0, 255);
    }

    // Bindless backends ignore fixed texture bindings; WebGPU uses slots 0 and 4-10.
    private static void BindMaterialTextures(IRhiCommandList cmd, MaterialInstance matInst)
    {
        cmd.SetTexture(0, matInst.BaseColorTexture);
        cmd.SetTexture(NormalTextureBindingSlot, matInst.NormalTexture);
        cmd.SetTexture(MetalRoughTextureBindingSlot, matInst.MetalRoughTexture);
        cmd.SetTexture(EmissiveTextureBindingSlot, matInst.EmissiveTexture);
        cmd.SetTexture(RampTextureBindingSlot, matInst.RampTexture);
        cmd.SetTexture(IlmTextureBindingSlot, matInst.IlmTexture);
        cmd.SetTexture(SdfFaceTextureBindingSlot, matInst.SdfFaceTexture);
        cmd.SetTexture(Custom0TextureBindingSlot, matInst.Custom0Texture);
    }

    private void EnsureMaterialTexturesBound(MaterialInstance matInst, AibouMaterial mat)
    {
        if (mat.BaseColorTexture.IsValid && !matInst.BaseColorTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.BaseColorTexture);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.BaseColor, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.NormalTexture.IsValid && !matInst.NormalTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.NormalTexture, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Normal, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.EmissiveTexture.IsValid && !matInst.EmissiveTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.EmissiveTexture);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Emissive, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.MetalRoughTexture.IsValid && !matInst.MetalRoughTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.MetalRoughTexture, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.MetalRough, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.RampTexture.IsValid && !matInst.RampTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.RampTexture, generateMips: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Ramp, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.IlmTexture.IsValid && !matInst.IlmTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.IlmTexture, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Ilm, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.SdfFaceTexture.IsValid && !matInst.SdfFaceTexture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.SdfFaceTexture, colorTexture: false);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.SdfFace, tex, _device.GetBindlessIndex(tex).Index);
        }
        if (mat.Custom0Texture.IsValid && !matInst.Custom0Texture.IsValid)
        {
            var tex = EnsureTextureUploaded(mat.Custom0Texture);
            if (tex.IsValid)
                matInst.SetTexture(MaterialTextureSlot.Custom0, tex, _device.GetBindlessIndex(tex).Index);
        }
    }

    internal bool HasTransparentDrawsInScene(RenderScene scene)
    {
        if (_content is null || _materialRegistry is null) return false;
        var instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            if (matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
                return true;
        }
        return false;
    }

    internal void SetTransparentRenderTargets(IRhiCommandList cmd, RhiTextureHandle hdrColor, RhiTextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1), depth);
    }

    internal void ExecuteSceneDraws(RenderGraphContext ctx, bool shadowOnly)
    {
        var view = RenderView.FromCamera(in ctx.Scene.Camera);
        ExecuteViewDraws(ctx, in view, viewBit: uint.MaxValue, shadowOnly: shadowOnly);
    }

    internal void ExecuteViewDraws(RenderGraphContext ctx, in RenderView view, uint viewBit, bool shadowOnly, bool depthPrePass = false, bool hairShadowOnly = false, bool excludeHairDepth = false)
    {
        var cmd = ctx.CommandList;
        bool useStencil = !shadowOnly && (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];

        var instances = ctx.Scene.GetInstancesSpan();
        if (_content is null) return;

        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        bool noMotion = (view.Flags & RenderViewFlags.NoMotionVectors) != 0;
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

        if (_useCustomMainOverride && !depthPrePass)
        {
            activePipeline = shadowOnly ? _shadowPipeline : (useStencil ? _mainStencilPipeline : _mainPipeline);
            cmd.SetPipeline(activePipeline);
        }

        for (int i = 0; i < instances.Length; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!shadowOnly && ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0)) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            if (hairShadowOnly && (matInst is null || !matInst.CastsHairShadow)) continue;
            if (excludeHairDepth && matInst is not null &&
                (matInst.CastsHairShadow || matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetWrite))
                continue;
            if (!shadowOnly && matInst is not null && matInst.RenderState.BlendMode != RhiBlendMode.Opaque)
            {
                // AlphaBlend / Additive materials are rendered in TransparentForwardPass.
                continue;
            }

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                inst.LastSelectedLod = lodIdx;
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        SkinnedDrawsDroppedLastFrame++;
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    ViewProj = Matrix4x4.Transpose(view.ViewProj),
                    PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                    LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                    World = Matrix4x4.Transpose(inst.WorldMatrix),
                    PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                    CameraPos = new Vector4(view.Position, 1f),
                    LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                    LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
                }
            };

            if (matInst is not null)
            {
                fcbUpload.MaterialCustom = matInst.CustomData;
            }
            SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst, view.Viewport);

            int localLightTotal = 0;
            if (!shadowOnly)
            {
                int ptCount = System.Math.Min(ctx.Scene.PointLightCount, RenderScene.MaxLocalLights);
                for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
                {
                    ref readonly var pl = ref ctx.Scene.PointLights[p];
                    fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(pl.Position, pl.Range),
                        ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                        DirectionAndType = Vector4.Zero,
                        SpotAngles = Vector4.Zero
                    };
                }

                int spCount = System.Math.Min(ctx.Scene.SpotLightCount, RenderScene.MaxLocalLights);
                for (int s = 0; s < spCount && localLightTotal < RenderScene.MaxLocalLights; s++)
                {
                    ref readonly var sl = ref ctx.Scene.SpotLights[s];
                    fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(sl.Position, sl.Range),
                        ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                        DirectionAndType = new Vector4(sl.Direction, 1f),
                        SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
                    };
                }
            }
            fcbUpload.Frame.LocalLightCounts = new Vector4(localLightTotal, noMotion ? 1f : 0f, (float)ctx.TotalTimeSeconds, 0f);

            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

            RhiTextureHandle boundTex = RhiTextureHandle.Invalid;
            if (matInst is not null)
            {
                if (!shadowOnly || (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0)
                {
                    EnsureMaterialTexturesBound(matInst, mat);
                    boundTex = matInst.BaseColorTexture;
                }

                if ((!_useCustomMainOverride || depthPrePass) && _shaderLibrary is not null)
                {
                    ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                    if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                    if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                    ShaderPassId passId = depthPrePass ? ShaderPassId.DepthPrePass
                        : shadowOnly ? ShaderPassId.ShadowCaster : ShaderPassId.ForwardMain;
                    byte targetLayout = depthPrePass ? PipelineVariantCache.TargetLayoutDepthPrePass : shadowOnly
                        ? PipelineVariantCache.TargetLayoutShadowCaster
                        : PipelineVariantCache.TargetLayoutForwardMain;

                    var state = depthPrePass
                        ? RenderStateKey.Create(matInst.RenderState.CullMode, RhiBlendMode.Opaque,
                            RhiDepthMode.ReadWriteLessEqual,
                            useStencil ? RenderStateKey.StencilPresetTestEqual : RenderStateKey.StencilPresetDisabled)
                        : useStencil
                        ? RenderStateKey.Create(
                            matInst.RenderState.CullMode,
                            matInst.RenderState.BlendMode,
                            matInst.RenderState.DepthMode,
                            RenderStateKey.StencilPresetTestEqual,
                            matInst.RenderState.ColorWriteEnabled,
                            matInst.RenderState.Topology)
                        : matInst.RenderState;

                    if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
                        cmd.SetStencilReference(useStencil ? view.StencilRef : matInst.StencilRef);

                    var psoKey = new PipelineVariantKey(
                        matInst.Template.Shader.Id,
                        passId,
                        targetLayout,
                        state,
                        matInst.GetPermutationKey(passId, drawFlags));

                    RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                    if (pipeline != activePipeline)
                    {
                        cmd.SetPipeline(pipeline);
                        activePipeline = pipeline;
                    }
                }

                var dcb = new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount,
                        Morph0 = morph0,
                        DrawFlags = matInst.DrawFlags,
                        Reserved = fcbUpload.ActiveMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount
                    }
                };
                MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            }
            else
            {
                var rc = new DrawRootConstants
                {
                    BaseColor = mat.BaseColorFactor,
                    ShadeColor = mat.MToonShadeColor,
                    MaterialParams = new Vector4(
                        mat.ShadingModel == MaterialShadingModel.MToon ? 1f : 0f,
                        mat.MetallicFactor,
                        mat.RoughnessFactor,
                        mat.MToonShadingShift),
                    MToonParams = new Vector4(mat.MToonShadingToony, mat.MToonRimFresnelPower, morph0, boneCount),
                    RimColor = new Vector4(mat.MToonRimColor, mat.AlphaCutoff),
                    BaseColorTexIdx = uint.MaxValue
                };
                MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            }

            cmd.SetConstantBuffer(1, frameCb, cbOffset);
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
            if (!shadowOnly)
            {
                if (matInst is not null)
                {
                    BindMaterialTextures(cmd, matInst);
                }
                else
                {
                    cmd.SetTexture(0, boundTex);
                }
            }
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

            DrawCallsLastFrame++;
        }
    }

    internal void ExecuteFxaa(RenderGraphContext ctx, RhiTextureHandle ldr, RhiTextureHandle output)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = output;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_options.RenderWidth, (int)_options.RenderHeight));
        cmd.SetPipeline(_fxaaPipeline);
        cmd.SetTexture(0, ldr);
        var constants = new FxaaRootConstants
        {
            LdrTextureIndex = _device.GetBindlessIndex(ldr).Index,
            Enabled = _options.DebugView == LightingDebugView.None && Scene.RetroDitherLevels <= 0f
                && Scene.OutputEncoding == OutputEncoding.Srgb ? 1u : 0u
        };
        MemoryMarshal.Cast<FxaaRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref constants, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    private void SetTransparentStencil(RenderGraphContext ctx, in RenderView view)
    {
        if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;

        var cmd = ctx.CommandList;
        bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }
    }

    internal void ExecuteOutlineDraws(RenderGraphContext ctx, RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors, RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth, RhiTextureHandle depth)
        {
            if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;
            var cmd = ctx.CommandList;
            _mrtScratch[0] = hdrColor;
            _mrtScratch[1] = motionVectors;
            _mrtScratch[2] = indirectColor;
            _mrtScratch[3] = normalDepth;
            cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 4), depth);
            var instances = ctx.Scene.GetInstancesSpan();
            int viewCount = System.Math.Max(1, ctx.Scene.ViewCount);
            RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
            for (int v = 0; v < viewCount; v++)
            {
                RenderView view = ctx.Scene.ViewCount == 0
                    ? RenderView.FromCamera(in ctx.Scene.Camera) : ctx.Scene.Views[v];
                RhiViewport viewport = view.Viewport.Width > 0 && view.Viewport.Height > 0
                    ? view.Viewport : new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight);
                cmd.SetViewport(in viewport);
                cmd.SetScissor(new RhiScissorRect((int)viewport.X, (int)viewport.Y,
                    (int)(viewport.X + viewport.Width), (int)(viewport.Y + viewport.Height)));
                uint viewBit = 1u << v;
                uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
                for (int i = 0; i < instances.Length; i++)
                {
                    ref readonly RenderInstance inst = ref instances[i];
                    if (!inst.Active || (inst.ViewMask & viewBit & cullMask) == 0) continue;
                    if (!_content.TryGetMaterial(inst.Material, out AibouMaterial? material) || material is null) continue;
                    MaterialInstance mat = _materialRegistry.Resolve(inst.Material, material);
                    if (mat.RenderState.BlendMode != RhiBlendMode.Opaque || mat.Params.Npr.W <= 0.0001f) continue;
                    EnsureMaterialTexturesBound(mat, material);
                    if (!_content.TryGetMesh(inst.Mesh, out AibouMesh? mesh) || mesh is null) continue;
                    if (_frameDrawCursor >= _maxDrawsPerFrame) { DrawsDroppedLastFrame++; continue; }
                    if (!_meshCache.TryGetValue(inst.Mesh.Id, out GpuMeshRecord gpuMesh))
                    {
                        EnsureMeshUploaded(inst.Mesh.Id, mesh);
                        gpuMesh = _meshCache[inst.Mesh.Id];
                    }

                    uint indexStart = 0;
                    uint indexCount = (uint)mesh.Indices.Length;
                    if (mesh.Lods.Length > 0)
                    {
                        int lod = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                        indexStart = mesh.Lods[lod].IndexOffset;
                        indexCount = mesh.Lods[lod].IndexCount;
                    }
                    uint boneCount = 0;
                    float morph0 = 0f;
                    ulong boneOffset = 0;
                    ReadOnlySpan<float> currWeights = default;
                    ReadOnlySpan<float> prevWeights = default;
                    int slot = _currentFrameSlot;
                    if (inst.Deformation.IsValid && _deformationProvider is not null &&
                        _deformationProvider.TryGetDeformation(inst.Deformation, out var deform))
                    {
                        boneCount = (uint)System.Math.Min(deform.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                        if (boneCount > 0)
                        {
                            boneOffset = GetBonePaletteOffset(inst.Deformation, in deform);
                            if (boneOffset == ulong.MaxValue)
                            {
                                SkinnedDrawsDroppedLastFrame++;
                                DrawsDroppedLastFrame++;
                                continue;
                            }
                        }
                        currWeights = deform.CurrentMorphWeights;
                        prevWeights = deform.PreviousMorphWeights;
                        if (!currWeights.IsEmpty) morph0 = currWeights[0];
                    }
                    var fcb = new FrameConstantUploadBlock
                    {
                        Frame = new FrameConstantBlock
                        {
                            ViewProj = Matrix4x4.Transpose(view.ViewProj),
                            PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                            World = Matrix4x4.Transpose(inst.WorldMatrix),
                            PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                            CameraPos = new Vector4(view.Position, 1f),
                            LocalLightCounts = new Vector4(0f,
                                (view.Flags & RenderViewFlags.NoMotionVectors) != 0 ? 1f : 0f,
                                (float)ctx.TotalTimeSeconds, 0f)
                        },
                        MaterialCustom = mat.CustomData
                    };
                    SetMorphWeights(ref fcb, currWeights, prevWeights, morph0, gpuMesh.MorphTargetCount);
                    SetNprFrameConstants(ref fcb, in inst, mesh, mat, view.Viewport);
                    ulong cbOffset = (ulong)_frameDrawCursor++ * FrameCbStride;
                    _device.UploadBufferData(_frameCbSlots[slot], MemoryMarshal.CreateReadOnlySpan(ref fcb, 1), cbOffset);

                    ShaderFeatureFlags features = ShaderFeatureFlags.None;
                    if (boneCount > 0) features |= ShaderFeatureFlags.Skinned;
                    if (gpuMesh.MorphTargetCount > 0) features |= ShaderFeatureFlags.Morph;
                    if ((mat.Features & ShaderFeatureFlags.AlphaTest) != 0)
                        features |= ShaderFeatureFlags.AlphaTest;
                    var state = RenderStateKey.Create(RhiCullMode.Front, RhiBlendMode.Opaque,
                        RhiDepthMode.ReadWriteLessEqual);
                    ShaderAsset? outlineAsset = mat.Template.Shader.GetPass(ShaderPassId.Outline) is not null
                        ? mat.Template.Shader
                        : _shaderLibrary.FindByName(ShaderLibrary.StandardTemplateName);
                    if (outlineAsset is null) continue;
                    var permutation = ShaderPermutationKey.Normalize(features, mat.Template.ShadingModel,
                        outlineAsset.SupportedFeatures, ShaderPassId.Outline);
                    var key = new PipelineVariantKey(outlineAsset.Id, ShaderPassId.Outline,
                        PipelineVariantCache.TargetLayoutOutline, state,
                        permutation);
                    RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in key);
                    if (pipeline != activePipeline) { cmd.SetPipeline(pipeline); activePipeline = pipeline; }
                    var draw = new DrawConstantBlock
                    {
                        Material = mat.Params,
                        Draw = new DrawGpuParams
                        {
                            BoneCount = boneCount, Morph0 = morph0, DrawFlags = mat.DrawFlags,
                            Reserved = fcb.ActiveMorphCount,
                            MorphTargetCount = gpuMesh.MorphTargetCount,
                            MorphVertexCount = gpuMesh.MorphVertexCount
                        }
                    };
                    MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref draw, 1))
                        .CopyTo(_rootConstScratch);
                    cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
                    cmd.SetConstantBuffer(1, _frameCbSlots[slot], cbOffset);
                    cmd.SetShaderResourceBuffer(2, _currBoneBuffers[slot], boneOffset);
                    cmd.SetShaderResourceBuffer(3, _prevBoneBuffers[slot], boneOffset);
                    cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
                    cmd.SetShaderResourceBuffer(RootSlots.SmoothedNormals, gpuMesh.SmoothedNormalBuffer);
                    BindMaterialTextures(cmd, mat);
                    cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
                    cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
                    cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);
                    DrawCallsLastFrame++;
                }
            }
        }

    internal void ExecuteEdgeOutlines(RenderGraphContext ctx, RhiTextureHandle hdr, RhiTextureHandle normalDepth)
    {
        if (!_edgeOutlinePipeline.IsValid)
        {
            if (_compiler is null || _shaderLibrary is null ||
                !_shaderLibrary.SourceProvider.TryReadSource("Hlsl/Passes/EdgeOutline.hlsl", out string source))
                throw new InvalidOperationException("The generated EdgeOutline shader is unavailable.");
            var vs = _compiler.Compile(new ShaderCompileRequest("EdgeOutlineVS", source,
                "EdgeOutlineVS", ShaderStage.Vertex));
            var ps = _compiler.Compile(new ShaderCompileRequest("EdgeOutlinePS", source,
                "EdgeOutlinePS", ShaderStage.Pixel));
            _edgeOutlinePipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vs.Bytecode,
                PixelShaderBytecode = ps.Bytecode,
                VertexLayout = [],
                ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None,
                BlendMode = RhiBlendMode.AlphaBlend,
                BindingModel = RhiBindingModel.Fullscreen,
                VertexEntryPoint = "EdgeOutlineVS",
                PixelEntryPoint = "EdgeOutlinePS",
                DebugName = "EdgeOutlinePSO"
            });
        }

        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdr;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_options.RenderWidth, (int)_options.RenderHeight));
        cmd.SetPipeline(_edgeOutlinePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        cmd.SetTexture(0, normalDepth);
        float strength = ctx.Scene.ScreenSpaceOutlineStrength > 0.0f
            ? ctx.Scene.ScreenSpaceOutlineStrength : 1.0f;
        var constants = new EdgeOutlineRootConstants
        {
            InkAndStrength = new Vector4(ctx.Scene.ScreenSpaceOutlineColor, strength),
            Parameters = new Vector4(_options.ScreenSpaceNormalThreshold,
                _options.ScreenSpaceDepthThreshold, 1.0f / _options.RenderWidth, 1.0f / _options.RenderHeight),
            TextureIndex = _device.GetBindlessIndex(normalDepth).Index,
            FogParams = new Vector4(ctx.Scene.FogStart, ctx.Scene.FogEnd, 0f, 0f),
            FogColor = new Vector4(ctx.Scene.FogColor, 0f)
        };
        MemoryMarshal.Cast<EdgeOutlineRootConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 20));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void ExecuteTransparentDraws(RenderGraphContext ctx, in RenderView view, uint viewBit)
    {
        if (_content is null || _materialRegistry is null || _shaderLibrary is null) return;
        var cmd = ctx.CommandList;
        SetTransparentStencil(ctx, in view);
        bool useStencil = (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        var instances = ctx.Scene.GetInstancesSpan();
        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        int sortCount = 0;

        for (int i = 0; i < instances.Length && sortCount < _transparentSortScratch.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            if (!inst.Active) continue;
            if ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            if (matInst.RenderState.BlendMode == RhiBlendMode.Opaque) continue;

            Vector3 worldPos = inst.WorldMatrix.Translation;
            float distSq = Vector3.DistanceSquared(view.Position, worldPos);
            _transparentSortScratch[sortCount++] = new TransparentDrawSortKey(i, distSq);
        }

        if (sortCount == 0) return;

        MemoryExtensions.Sort(_transparentSortScratch.AsSpan(0, sortCount), default(TransparentDrawSortKeyComparer));

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];
        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;

        for (int sIdx = 0; sIdx < sortCount; sIdx++)
        {
            int idx = _transparentSortScratch[sIdx].InstanceIndex;
            ref var inst = ref instances[idx];
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                inst.LastSelectedLod = lodIdx;
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        SkinnedDrawsDroppedLastFrame++;
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            var matInst = _materialRegistry.Resolve(inst.Material, mat);
            EnsureMaterialTexturesBound(matInst, mat);

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    ViewProj = Matrix4x4.Transpose(view.ViewProj),
                    PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                    LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                    World = Matrix4x4.Transpose(inst.WorldMatrix),
                    PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                    CameraPos = new Vector4(view.Position, 1f),
                    LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                    LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
                },
                MaterialCustom = matInst.CustomData
            };
            SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst, view.Viewport);

            int localLightTotal = 0;
            int ptCount = System.Math.Min(ctx.Scene.PointLightCount, RenderScene.MaxLocalLights);
            for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
            {
                ref readonly var pl = ref ctx.Scene.PointLights[p];
                fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                {
                    PositionAndRange = new Vector4(pl.Position, pl.Range),
                    ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                    DirectionAndType = Vector4.Zero,
                    SpotAngles = Vector4.Zero
                };
            }
            int spCount = System.Math.Min(ctx.Scene.SpotLightCount, RenderScene.MaxLocalLights);
            for (int sp = 0; sp < spCount && localLightTotal < RenderScene.MaxLocalLights; sp++)
            {
                ref readonly var sl = ref ctx.Scene.SpotLights[sp];
                fcbUpload.Frame.LocalLights[localLightTotal++] = new LocalLightGpuData
                {
                    PositionAndRange = new Vector4(sl.Position, sl.Range),
                    ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                    DirectionAndType = new Vector4(sl.Direction, 1f),
                    SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
                };
            }
            fcbUpload.Frame.LocalLightCounts = new Vector4(localLightTotal, 1f, (float)ctx.TotalTimeSeconds, 0f);

            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

            ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
            if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
            if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

            var state = useStencil
                ? RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    matInst.RenderState.BlendMode,
                    RhiDepthMode.ReadOnlyLessEqual,
                    RenderStateKey.StencilPresetTestEqual,
                    colorWrite: true,
                    topology: matInst.RenderState.Topology)
                : matInst.RenderState.StencilPreset == RenderStateKey.StencilPresetDisabled
                    ? RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        matInst.RenderState.BlendMode,
                        RhiDepthMode.ReadOnlyLessEqual,
                        colorWrite: true,
                        topology: matInst.RenderState.Topology)
                    : matInst.RenderState;

            if (state.StencilPreset != RenderStateKey.StencilPresetDisabled)
                cmd.SetStencilReference(useStencil ? view.StencilRef : matInst.StencilRef);

            var psoKey = new PipelineVariantKey(
                matInst.Template.Shader.Id,
                ShaderPassId.Transparent,
                PipelineVariantCache.TargetLayoutTransparent,
                state,
                matInst.GetPermutationKey(ShaderPassId.Transparent, drawFlags));

            RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
            if (pipeline != activePipeline)
            {
                cmd.SetPipeline(pipeline);
                activePipeline = pipeline;
            }

            var dcb = new DrawConstantBlock
            {
                Material = matInst.Params,
                Draw = new DrawGpuParams
                {
                    BoneCount = boneCount,
                    Morph0 = morph0,
                    DrawFlags = matInst.DrawFlags,
                    Reserved = fcbUpload.ActiveMorphCount,
                    MorphTargetCount = gpuMesh.MorphTargetCount,
                    MorphVertexCount = gpuMesh.MorphVertexCount
                }
            };
            MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);

            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            cmd.SetConstantBuffer(1, frameCb, cbOffset);
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            BindMaterialTextures(cmd, matInst);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

            DrawCallsLastFrame++;
        }
    }

    internal void ExecuteBloom(RenderGraphContext ctx, RhiTextureHandle source, RhiTextureHandle target,
        uint width, uint height, float threshold, bool upsample, bool firstDownsample = false)
    {
        var cmd = ctx.CommandList;
        Span<RhiResourceBarrier> barrier = stackalloc RhiResourceBarrier[1];
        barrier[0] = RhiResourceBarrier.Transition(target, RhiResourceState.ShaderResource, RhiResourceState.RenderTarget);
        cmd.ResourceBarrier(barrier);
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, width, height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        cmd.SetPipeline(upsample ? _bloomUpPipeline : _bloomDownPipeline);
        cmd.SetTexture(0, source);
        var rc = new BloomRootConstants
        {
            SourceTextureIndex = _device.GetBindlessIndex(source).Index,
            Threshold = threshold,
            Mode = upsample ? 1u : firstDownsample ? 0u : 2u,
            SoftKnee = Scene.BloomSoftKnee
        };
        MemoryMarshal.Cast<BloomRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        barrier[0] = RhiResourceBarrier.Transition(target, RhiResourceState.RenderTarget, RhiResourceState.ShaderResource);
        cmd.ResourceBarrier(barrier);
        DrawCallsLastFrame++;
    }

    internal void ExecuteRetroPost(RenderGraphContext ctx, RhiTextureHandle source, RhiTextureHandle previous,
        RhiTextureHandle target)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_options.RenderWidth, (int)_options.RenderHeight));
        cmd.SetPipeline(_retroPostPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, previous);
        var rc = new RetroPostRootConstants
        {
            SceneTextureIndex = _device.GetBindlessIndex(source).Index,
            HistoryTextureIndex = _device.GetBindlessIndex(previous).Index,
            DitherLevels = Scene.RetroFeedbackThreshold,
            FeedbackStrength = _retroHistoryValid ? Math.Clamp(Scene.RetroFeedbackStrength, 0f,
                Scene.RetroFeedbackRecursive ? 0.90f : 0.95f) : 0f,
            FrameIndex = (uint)ctx.FrameIndex
        };
        MemoryMarshal.Cast<RetroPostRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
        _retroHistoryValid = true;
    }

    internal void ExecutePostProcess(RenderGraphContext ctx, RhiTextureHandle hdrTarget, RhiTextureHandle backBuffer,
        RhiTextureHandle bloomTexture = default)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, _options.RenderWidth, _options.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_options.RenderWidth, (int)_options.RenderHeight));
        cmd.SetPipeline(_postPipeline);
        cmd.SetTexture(0, hdrTarget);
        if (bloomTexture.IsValid) cmd.SetTexture(1, bloomTexture);
        if (Scene.ColorGradingLut.IsValid) cmd.SetTexture(2, Scene.ColorGradingLut);

        var rc = new PostRootConstants
        {
            HdrTextureIndex = _device.GetBindlessIndex(hdrTarget).Index,
            Exposure = Scene.Exposure,
            VignetteStrength = Scene.VignetteStrength,
            TimeSeconds = (float)ctx.TotalTimeSeconds,
            Flags = (_options.DebugView != LightingDebugView.None ? 1u : 0u) |
                (_options.EnableRetroPost && Scene.RetroDitherLevels > 0f ? 4u : 0u) |
                (Scene.RetroPostMode == 1u ? 8u : 0u) |
                (Scene.RetroDedither ? 16u : 0u) |
                (Scene.RetroPostMode == 2u ? 32u : 0u) |
                (Scene.Retro3dfx22BitFilter && Scene.RetroPostMode == 1u ? 64u : 0u),
            TonemapMode = (uint)Scene.Tonemap,
            OutputEncoding = (uint)Scene.OutputEncoding,
            BloomTextureIndex = bloomTexture.IsValid ? _device.GetBindlessIndex(bloomTexture).Index : uint.MaxValue,
            BloomIntensity = bloomTexture.IsValid ? Scene.BloomIntensity : 0f,
            ColorGradingLutIndex = Scene.ColorGradingLut.IsValid ? _device.GetBindlessIndex(Scene.ColorGradingLut).Index : uint.MaxValue,
            ColorGradingLutIntensity = Scene.ColorGradingLutIntensity,
            RetroDitherLevels = Scene.RetroDitherLevels,
            FrameIndex = (uint)ctx.FrameIndex
        };
        MemoryMarshal.Cast<PostRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 16));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void BindMainLightingResources(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default)
    {
        _lightingBlock.TexIndices = new UInt4(
            shadow.IsValid ? _device.GetBindlessIndex(shadow).Index : uint.MaxValue,
            ibl.IsValid ? _device.GetBindlessIndex(ibl).Index : uint.MaxValue,
            gi.IsValid ? _device.GetBindlessIndex(gi).Index : uint.MaxValue,
            _lightingBlock.TexIndices.W);
        _lightingBlock.SceneDepthTex = new UInt4(
            sceneDepthCopy.IsValid ? _device.GetBindlessIndex(sceneDepthCopy).Index : uint.MaxValue,
            hairShadowMask.IsValid ? _device.GetBindlessIndex(hairShadowMask).Index : uint.MaxValue,
            sceneDepthNoHair.IsValid ? _device.GetBindlessIndex(sceneDepthNoHair).Index : uint.MaxValue, 0u);
        UploadLightingConstants();
        BindMainLightingTextures(cmd, shadow, ibl, gi, sceneDepthCopy, hairShadowMask, sceneDepthNoHair);
    }

    internal void BindMainLightingTextures(IRhiCommandList cmd, RhiTextureHandle shadow, RhiTextureHandle ibl, RhiTextureHandle gi,
        RhiTextureHandle sceneDepthCopy = default, RhiTextureHandle hairShadowMask = default,
        RhiTextureHandle sceneDepthNoHair = default)
    {
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        if (shadow.IsValid) cmd.SetTexture(1, shadow);
        if (ibl.IsValid) cmd.SetTexture(2, ibl);
        if (gi.IsValid) cmd.SetTexture(3, gi);
        cmd.SetTexture(11, sceneDepthCopy);
        cmd.SetTexture(12, hairShadowMask);
        cmd.SetTexture(13, sceneDepthNoHair);
    }

    internal void ExecuteShadowCascadeDraws(RenderGraphContext ctx, RhiTextureHandle shadowDepth, uint tileSize)
    {
        var cmd = ctx.CommandList;
        cmd.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, shadowDepth);
        cmd.ClearDepthStencil(shadowDepth, 1.0f, 0);

        if (!ctx.Scene.SunLight.CastsShadows || _content is null) return;

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (_useCustomMainOverride)
        {
            activePipeline = _shadowPipeline;
            cmd.SetPipeline(activePipeline);
        }
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];
        var instances = ctx.Scene.GetInstancesSpan();

        ref readonly var cascades = ref _lightingBuilder.Cascades;
        Matrix4x4 lightView = cascades.LightView;

        for (int c = 0; c < 4; c++)
        {
            uint ox = (uint)(c & 1) * tileSize;
            uint oy = (uint)(c >> 1) * tileSize;
            cmd.SetViewport(new RhiViewport(ox, oy, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, (int)oy, (int)(ox + tileSize), (int)(oy + tileSize)));

            Matrix4x4 cascadeVp = c switch
            {
                0 => cascades.ViewProj0,
                1 => cascades.ViewProj1,
                2 => cascades.ViewProj2,
                _ => cascades.ViewProj3
            };
            Vector4 boundsXY = c switch
            {
                0 => cascades.BoundsXY0,
                1 => cascades.BoundsXY1,
                2 => cascades.BoundsXY2,
                _ => cascades.BoundsXY3
            };
            float farZ = c switch
            {
                0 => cascades.FarZ.X,
                1 => cascades.FarZ.Y,
                2 => cascades.FarZ.Z,
                _ => cascades.FarZ.W
            };
            Matrix4x4 transposedVp = Matrix4x4.Transpose(cascadeVp);

            for (int i = 0; i < instances.Length; i++)
            {
                ref var inst = ref instances[i];
                if (!inst.Active) continue;
                if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
                if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

                // Light-space sphere culling against this cascade's orthographic bounds
                Vector3 boundsCenter = mesh.Bounds.Center;
                float boundsRadius = mesh.Bounds.Extents.Length();
                if (boundsRadius > 0.0f)
                {
                    Vector3 centerWorld = Vector3.Transform(boundsCenter, inst.WorldMatrix);
                    float maxScale = ComputeMaxAxisScale(in inst.WorldMatrix);
                    float worldRadius = boundsRadius * maxScale;
                    Vector3 lc = Vector3.Transform(centerWorld, lightView);
                    if (lc.X + worldRadius < boundsXY.X || lc.X - worldRadius > boundsXY.Y ||
                        lc.Y + worldRadius < boundsXY.Z || lc.Y - worldRadius > boundsXY.W ||
                        lc.Z + worldRadius < farZ)
                    {
                        continue;
                    }
                }

                if (_frameDrawCursor >= _maxDrawsPerFrame)
                {
                    DrawsDroppedLastFrame++;
                    continue;
                }

                if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
                {
                    EnsureMeshUploaded(inst.Mesh.Id, mesh);
                    gpuMesh = _meshCache[inst.Mesh.Id];
                }

                uint indexStart = 0;
                uint indexCount = (uint)mesh.Indices.Length;
                if (mesh.Lods.Length > 0)
                {
                    int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                    var lod = mesh.Lods[lodIdx];
                    indexStart = lod.IndexOffset;
                    indexCount = lod.IndexCount;
                }

                uint boneCount = 0;
                float morph0 = 0f;
                ReadOnlySpan<float> morphCurr = default;
                ReadOnlySpan<float> morphPrev = default;
                ulong boneByteOffset = 0;
                if (inst.Deformation.IsValid && _deformationProvider is not null &&
                    _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
                {
                    boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                    if (boneCount > 0)
                    {
                        boneByteOffset = GetBonePaletteOffset(inst.Deformation, in defData);
                        if (boneByteOffset == ulong.MaxValue)
                        {
                            SkinnedDrawsDroppedLastFrame++;
                            DrawsDroppedLastFrame++;
                            continue;
                        }
                    }
                    if (!defData.CurrentMorphWeights.IsEmpty)
                    {
                        morph0 = defData.CurrentMorphWeights[0];
                    }
                    morphCurr = defData.CurrentMorphWeights;
                    morphPrev = defData.PreviousMorphWeights;
                }

                MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
                bool alphaTest = matInst is not null && (matInst.Features & ShaderFeatureFlags.AlphaTest) != 0;
                if (alphaTest && matInst is not null)
                {
                    EnsureMaterialTexturesBound(matInst, mat);
                }

                var fcbUpload = new FrameConstantUploadBlock
                {
                    Frame = new FrameConstantBlock
                    {
                        LightViewProj = transposedVp,
                        World = Matrix4x4.Transpose(inst.WorldMatrix)
                    }
                };
                if (matInst is not null)
                {
                    fcbUpload.MaterialCustom = matInst.CustomData;
                }
                SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
                SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst);
                int drawSlot = _frameDrawCursor++;
                ulong cbOffset = (ulong)drawSlot * FrameCbStride;
                _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

                if (matInst is not null && !_useCustomMainOverride && _shaderLibrary is not null)
                {
                    ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                    if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                    if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                    var shadowState = RenderStateKey.Create(
                        matInst.RenderState.CullMode,
                        RhiBlendMode.Opaque,
                        RhiDepthMode.ReadWriteLessEqual);

                    var psoKey = new PipelineVariantKey(
                        matInst.Template.Shader.Id,
                        ShaderPassId.ShadowCaster,
                        PipelineVariantCache.TargetLayoutShadowCaster,
                        shadowState,
                        matInst.GetPermutationKey(ShaderPassId.ShadowCaster, drawFlags));

                    RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                    if (pipeline != activePipeline)
                    {
                        cmd.SetPipeline(pipeline);
                        activePipeline = pipeline;
                    }

                    var dcb = new DrawConstantBlock
                    {
                        Material = matInst.Params,
                        Draw = new DrawGpuParams
                        {
                            BoneCount = boneCount, Morph0 = morph0,
                            Reserved = fcbUpload.ActiveMorphCount,
                            MorphTargetCount = gpuMesh.MorphTargetCount,
                            MorphVertexCount = gpuMesh.MorphVertexCount
                        }
                    };
                    MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                    cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
                    if (alphaTest)
                    {
                        cmd.SetTexture(0, matInst.BaseColorTexture);
                    }
                }
                else
                {
                    var rc = new DrawRootConstants
                    {
                        MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                        BaseColorTexIdx = uint.MaxValue
                    };
                    MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                    cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
                }

                cmd.SetConstantBuffer(1, frameCb, cbOffset);
                cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
                cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
                cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
                cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
                cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
                cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

                ShadowDrawsLastFrame++;
                DrawCallsLastFrame++;
            }
        }
    }

    internal void ExecuteRsmDraws(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle rsmDepth,
        uint size)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = rsmAlbedo;
        _mrtScratch[1] = rsmNormal;
        _mrtScratch[2] = rsmPosition;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 3), rsmDepth);
        cmd.ClearRenderTarget(rsmAlbedo, Color4.Transparent);
        cmd.ClearRenderTarget(rsmNormal, Color4.Transparent);
        cmd.ClearRenderTarget(rsmPosition, Color4.Transparent);
        cmd.ClearDepthStencil(rsmDepth, 1.0f, 0);
        cmd.SetViewport(new RhiViewport(0, 0, size, size));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));

        _lightingBlock.RsmTexIndices = new UInt4(
            _device.GetBindlessIndex(rsmAlbedo).Index,
            _device.GetBindlessIndex(rsmNormal).Index,
            _device.GetBindlessIndex(rsmPosition).Index,
            size);
        UploadLightingConstants();

        if (_content is null) return;

        RhiPipelineHandle activePipeline = RhiPipelineHandle.Invalid;
        if (_useCustomMainOverride)
        {
            activePipeline = _rsmPipeline;
            cmd.SetPipeline(activePipeline);
        }
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        int slot = _currentFrameSlot;
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];
        var instances = ctx.Scene.GetInstancesSpan();
        Matrix4x4 rsmVpT = Matrix4x4.Transpose(_lightingBuilder.RsmViewProj);

        for (int i = 0; i < instances.Length; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;
            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            uint indexCount = (uint)mesh.Indices.Length;
            uint boneCount = 0;
            float morph0 = 0f;
            ReadOnlySpan<float> morphCurr = default;
            ReadOnlySpan<float> morphPrev = default;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    boneByteOffset = GetBonePaletteOffset(inst.Deformation, in defData);
                    if (boneByteOffset == ulong.MaxValue)
                    {
                        SkinnedDrawsDroppedLastFrame++;
                        DrawsDroppedLastFrame++;
                        continue;
                    }
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
                morphCurr = defData.CurrentMorphWeights;
                morphPrev = defData.PreviousMorphWeights;
            }

            MaterialInstance? matInst = _materialRegistry?.Resolve(inst.Material, mat);
            if (matInst is not null)
            {
                EnsureMaterialTexturesBound(matInst, mat);
            }

            var fcbUpload = new FrameConstantUploadBlock
            {
                Frame = new FrameConstantBlock
                {
                    LightViewProj = rsmVpT,
                    World = Matrix4x4.Transpose(inst.WorldMatrix)
                }
            };
            if (matInst is not null)
            {
                fcbUpload.MaterialCustom = matInst.CustomData;
            }
            SetMorphWeights(ref fcbUpload, morphCurr, morphPrev, morph0, gpuMesh.MorphTargetCount);
            SetNprFrameConstants(ref fcbUpload, in inst, mesh, matInst);
            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcbUpload, 1), cbOffset);

            RhiTextureHandle boundTex = matInst?.BaseColorTexture ?? RhiTextureHandle.Invalid;
            if (matInst is not null && !_useCustomMainOverride && _shaderLibrary is not null)
            {
                ShaderFeatureFlags drawFlags = ShaderFeatureFlags.None;
                if (boneCount > 0) drawFlags |= ShaderFeatureFlags.Skinned;
                if (gpuMesh.MorphTargetCount > 0) drawFlags |= ShaderFeatureFlags.Morph;

                var rsmState = RenderStateKey.Create(
                    matInst.RenderState.CullMode,
                    RhiBlendMode.Opaque,
                    RhiDepthMode.ReadWriteLessEqual);

                var psoKey = new PipelineVariantKey(
                    matInst.Template.Shader.Id,
                    ShaderPassId.RsmCaster,
                    PipelineVariantCache.TargetLayoutRsmCaster,
                    rsmState,
                    matInst.GetPermutationKey(ShaderPassId.RsmCaster, drawFlags));

                RhiPipelineHandle pipeline = _shaderLibrary.Pipelines.Get(in psoKey);
                if (pipeline != activePipeline)
                {
                    cmd.SetPipeline(pipeline);
                    activePipeline = pipeline;
                }

                var dcb = new DrawConstantBlock
                {
                    Material = matInst.Params,
                    Draw = new DrawGpuParams
                    {
                        BoneCount = boneCount, Morph0 = morph0,
                        Reserved = fcbUpload.ActiveMorphCount,
                        MorphTargetCount = gpuMesh.MorphTargetCount,
                        MorphVertexCount = gpuMesh.MorphVertexCount
                    }
                };
                MemoryMarshal.Cast<DrawConstantBlock, uint>(MemoryMarshal.CreateReadOnlySpan(ref dcb, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 40));
            }
            else
            {
                uint baseTexBindless = boundTex.IsValid ? _device.GetBindlessIndex(boundTex).Index : uint.MaxValue;
                var rc = new DrawRootConstants
                {
                    BaseColor = mat.BaseColorFactor,
                    MToonParams = new Vector4(0f, 0f, morph0, boneCount),
                    RimColor = new Vector4(0f, 0f, 0f, mat.AlphaCutoff),
                    BaseColorTexIdx = baseTexBindless
                };
                MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
                cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            }

            cmd.SetConstantBuffer(1, frameCb, cbOffset);
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(RootSlots.MorphDeltas, gpuMesh.MorphDeltaBuffer);
            cmd.SetTexture(0, boundTex);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, 0, 0, 0);
            DrawCallsLastFrame++;
        }
    }

    internal void ExecuteIblBake(RenderGraphContext ctx, RhiTextureHandle iblAtlas)
    {
        if (!_lightingBuilder.IblDirty) return;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = iblAtlas;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetPipeline(_iblBakePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        const uint tileSize = SkyIblBakePass.TileSize;
        for (uint level = 0; level < SkyIblBakePass.LevelCount; level++)
        {
            uint ox = level * tileSize;
            cmd.SetViewport(new RhiViewport(ox, 0, tileSize, tileSize));
            cmd.SetScissor(new RhiScissorRect((int)ox, 0, (int)(ox + tileSize), (int)tileSize));

            var rc = new IblBakeRootConstants
            {
                Level = level,
                TileSize = tileSize,
                SampleCount = 64u,
                Roughness = level / (float)(SkyIblBakePass.LevelCount - 1),
                InvTileSize = 1.0f / tileSize
            };
            MemoryMarshal.Cast<IblBakeRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
            cmd.DrawInstanced(3);
            DrawCallsLastFrame++;
        }

        _lightingBuilder.IblDirty = false;
    }

    internal void ExecuteSkyDraw(RenderGraphContext ctx, RhiTextureHandle hdrColor, RhiTextureHandle depth, in RenderView view, uint width, uint height)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1), depth);
        cmd.SetPipeline(_skyPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);

        // Reconstruct unjittered view-projection for crisp sky rays
        Matrix4x4 vp = view.ViewProj;
        Matrix4x4.Invert(vp, out Matrix4x4 invVp);

        var sun = ctx.Scene.SunLight;
        var rc = new SkyRootConstants
        {
            InvViewProj = invVp,
            Flags = 0u,
            SunColorR = sun.Color.X * sun.Intensity,
            SunColorG = sun.Color.Y * sun.Intensity,
            SunColorB = sun.Color.Z * sun.Intensity
        };
        MemoryMarshal.Cast<SkyRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 20));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void ExecuteGtao(RenderGraphContext ctx, RhiTextureHandle normalDepth, RhiTextureHandle aoRaw)
    {
        uint halfW = System.Math.Max(1u, _options.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, _options.RenderHeight / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = aoRaw;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, halfW, halfH));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)halfW, (int)halfH));
        cmd.SetPipeline(_gtaoPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        cmd.SetTexture(0, normalDepth);

        ref readonly var cam = ref ctx.Scene.Camera;
        float aspect = cam.ViewportHeight > 0 ? (float)cam.ViewportWidth / cam.ViewportHeight : 16f / 9f;
        float tanHalfFovY = MathF.Tan(cam.FovYRadians * 0.5f);
        float tanHalfFovX = tanHalfFovY * aspect;
        float p00 = 1.0f / System.Math.Max(tanHalfFovX, 1e-4f);

        Matrix4x4 view = cam.ViewMatrix;
        var rc = new GtaoRootConstants
        {
            NormalDepthIdx = _device.GetBindlessIndex(normalDepth).Index,
            FrameIndex = (uint)ctx.FrameIndex,
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH),
            ProjInfo = new Vector4(tanHalfFovX, tanHalfFovY, p00 * 0.5f * halfW, 0f),
            ViewRow0 = new Vector4(view.M11, view.M21, view.M31, 0f),
            ViewRow1 = new Vector4(view.M12, view.M22, view.M32, 0f),
            ViewRow2 = new Vector4(view.M13, view.M23, view.M33, 0f),
            Params = new Vector4(1.0f, 2.0f, _options.ShadowDistance, 0.35f)
        };
        MemoryMarshal.Cast<GtaoRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void ExecuteAoBlur(RenderGraphContext ctx, RhiTextureHandle aoRaw, RhiTextureHandle aoFinal)
    {
        uint halfW = System.Math.Max(1u, _options.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, _options.RenderHeight / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = aoFinal;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, halfW, halfH));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)halfW, (int)halfH));
        cmd.SetPipeline(_aoBlurPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        cmd.SetTexture(0, aoRaw);

        var rc = new AoBlurRootConstants
        {
            AoRawIdx = _device.GetBindlessIndex(aoRaw).Index,
            DepthSigma = 0.05f,
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH)
        };
        MemoryMarshal.Cast<AoBlurRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void ExecuteIndirectComposite(
        RenderGraphContext ctx,
        RhiTextureHandle hdrColor,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle aoFinal)
    {
        uint w = _options.RenderWidth;
        uint h = _options.RenderHeight;
        uint halfW = System.Math.Max(1u, w / 2u);
        uint halfH = System.Math.Max(1u, h / 2u);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = hdrColor;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, w, h));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));

        bool isDebug = _options.DebugView != LightingDebugView.None;
        cmd.SetPipeline(isDebug ? _compositeDebugPipeline : _compositeAddPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        cmd.SetTexture(0, indirectColor);
        if (aoFinal.IsValid) cmd.SetTexture(1, aoFinal);
        cmd.SetTexture(2, normalDepth);

        var rc = new CompositeRootConstants
        {
            IndirectIdx = _device.GetBindlessIndex(indirectColor).Index,
            AoFinalIdx = aoFinal.IsValid ? _device.GetBindlessIndex(aoFinal).Index : uint.MaxValue,
            NormalDepthIdx = _device.GetBindlessIndex(normalDepth).Index,
            DebugView = (uint)_options.DebugView,
            InvFullRes = new Vector2(1.0f / w, 1.0f / h),
            InvHalfRes = new Vector2(1.0f / halfW, 1.0f / halfH),
            Flags = aoFinal.IsValid ? 1u : 0u,
            AoIntensity = 1.0f
        };
        MemoryMarshal.Cast<CompositeRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 12));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void ExecuteProbeGiUpdate(
        RenderGraphContext ctx,
        RhiTextureHandle rsmAlbedo,
        RhiTextureHandle rsmNormal,
        RhiTextureHandle rsmPosition,
        RhiTextureHandle prevAtlas,
        RhiTextureHandle currAtlas)
    {
        uint atlasW = System.Math.Max(6u, _lightingBuilder.GiAtlasWidth);
        uint atlasH = System.Math.Max(4u, _lightingBuilder.GiAtlasHeight);
        uint rsmSize = System.Math.Max(32u, _options.RsmSize);
        const uint samplesPerProbe = 64u;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = currAtlas;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, atlasW, atlasH));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)atlasW, (int)atlasH));
        cmd.SetPipeline(_giUpdatePipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, _lightingCbSlots[_currentFrameSlot]);
        cmd.SetTexture(0, rsmAlbedo);
        cmd.SetTexture(1, rsmNormal);
        cmd.SetTexture(2, rsmPosition);
        cmd.SetTexture(3, prevAtlas);

        float spacing = System.Math.Max(0.1f, ctx.Scene.GiVolume.Spacing);
        float sampleArea = _lightingBuilder.RsmTexelArea * ((float)(rsmSize * rsmSize) / samplesPerProbe);
        bool firstFrame = _giFrameCount == 0;

        var rc = new GiUpdateRootConstants
        {
            PrevAtlasIdx = firstFrame ? uint.MaxValue : _device.GetBindlessIndex(prevAtlas).Index,
            FrameIndex = (uint)ctx.FrameIndex,
            SamplesPerProbe = samplesPerProbe,
            Flags = firstFrame ? 1u : 0u,
            Hysteresis = firstFrame ? 1.0f : 0.1f,
            TexelArea = sampleArea,
            MinDist2 = spacing * spacing,
            SunIntensity = System.Math.Max(0.0f, ctx.Scene.SunLight.Intensity)
        };
        MemoryMarshal.Cast<GiUpdateRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    private static float ComputeMaxAxisScale(in Matrix4x4 m)
    {
        float sx = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12 + m.M13 * m.M13);
        float sy = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22 + m.M23 * m.M23);
        float sz = MathF.Sqrt(m.M31 * m.M31 + m.M32 * m.M32 + m.M33 * m.M33);
        return System.Math.Max(sx, System.Math.Max(sy, sz));
    }

    internal void SetMainRenderTargets(
        IRhiCommandList cmd,
        RhiTextureHandle hdrColor,
        RhiTextureHandle motionVectors,
        RhiTextureHandle indirectColor,
        RhiTextureHandle normalDepth,
        RhiTextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        _mrtScratch[1] = motionVectors;
        _mrtScratch[2] = indirectColor;
        _mrtScratch[3] = normalDepth;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 4), depth);
    }

    public void Shutdown()
    {
        _device.WaitIdle();
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _renderGraph.Dispose();
        _integerUpscalePass?.Dispose();
        foreach (var kv in _meshCache)
        {
            _device.DestroyBuffer(kv.Value.VertexBuffer);
            _device.DestroyBuffer(kv.Value.IndexBuffer);
            if (kv.Value.MorphDeltaBuffer.IsValid && kv.Value.MorphDeltaBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(kv.Value.MorphDeltaBuffer);
            if (kv.Value.SmoothedNormalBuffer.IsValid && kv.Value.SmoothedNormalBuffer != _zeroMorphDeltaBuffer)
                _device.DestroyBuffer(kv.Value.SmoothedNormalBuffer);
        }
        _meshCache.Clear();
        if (_zeroMorphDeltaBuffer.IsValid) _device.DestroyBuffer(_zeroMorphDeltaBuffer);
        foreach (var kv in _textureCache)
        {
            _device.DestroyTexture(kv.Value);
        }
        _textureCache.Clear();
        for (int i = 0; i < 3; i++)
        {
            if (_frameCbSlots[i].IsValid) _device.DestroyBuffer(_frameCbSlots[i]);
            if (_lightingCbSlots[i].IsValid) _device.DestroyBuffer(_lightingCbSlots[i]);
            if (_currBoneBuffers[i].IsValid) _device.DestroyBuffer(_currBoneBuffers[i]);
            if (_prevBoneBuffers[i].IsValid) _device.DestroyBuffer(_prevBoneBuffers[i]);
        }
        if (_shadowPipeline.IsValid) _device.DestroyPipeline(_shadowPipeline);
        if (_rsmPipeline.IsValid) _device.DestroyPipeline(_rsmPipeline);
        if (_mainPipeline.IsValid) _device.DestroyPipeline(_mainPipeline);
        if (_mainStencilPipeline.IsValid) _device.DestroyPipeline(_mainStencilPipeline);
        if (_skyPipeline.IsValid) _device.DestroyPipeline(_skyPipeline);
        if (_iblBakePipeline.IsValid) _device.DestroyPipeline(_iblBakePipeline);
        if (_gtaoPipeline.IsValid) _device.DestroyPipeline(_gtaoPipeline);
        if (_aoBlurPipeline.IsValid) _device.DestroyPipeline(_aoBlurPipeline);
        if (_compositeAddPipeline.IsValid) _device.DestroyPipeline(_compositeAddPipeline);
        if (_compositeDebugPipeline.IsValid) _device.DestroyPipeline(_compositeDebugPipeline);
        if (_edgeOutlinePipeline.IsValid) _device.DestroyPipeline(_edgeOutlinePipeline);
        if (_giUpdatePipeline.IsValid) _device.DestroyPipeline(_giUpdatePipeline);
        if (_postPipeline.IsValid) _device.DestroyPipeline(_postPipeline);
        if (_fxaaPipeline.IsValid) _device.DestroyPipeline(_fxaaPipeline);
        if (_bloomDownPipeline.IsValid) _device.DestroyPipeline(_bloomDownPipeline);
        if (_bloomUpPipeline.IsValid) _device.DestroyPipeline(_bloomUpPipeline);
        if (_retroPostPipeline.IsValid) _device.DestroyPipeline(_retroPostPipeline);
        _shaderLibrary?.Pipelines.Clear();
    }
}
