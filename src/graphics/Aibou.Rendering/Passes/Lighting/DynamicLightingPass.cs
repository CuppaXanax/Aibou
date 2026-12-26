using System.Runtime.InteropServices;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Reference;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class DynamicLightingPass : IRenderPass, IManagedPipelinePass
{
    private const uint GroupSize = 8u;
    private const int RootConstantWordCount = 28;
    private const int DenoiseRootConstantWordCount = 8;
    private readonly DynamicLightingGpuResources?[] _views = new DynamicLightingGpuResources?[RenderScene.MaxViews];
    private readonly uint[] _resetVersions = new uint[RenderScene.MaxViews];
    private readonly ulong[] _lastFrames = new ulong[RenderScene.MaxViews];
    private readonly uint[] _rootConstantScratch = new uint[RootConstantWordCount];
    private readonly uint[] _denoiseRootConstantScratch = new uint[DenoiseRootConstantWordCount];
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _hdr;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;
    private RhiPipelineHandle _denoisePipeline;
    private bool _useRayQueries;

    public string Name => nameof(DynamicLightingPass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 23;

    public void Setup(RenderGraphBuilder builder)
    {
        _normalDepth = builder.FindTexture("NormalDepth");
        _hdr = builder.FindTexture("HdrColor");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdr, RhiResourceState.UnorderedAccess);
    }

    public void Initialize(RendererSubsystem renderer)
    {
        IRhiDevice device = renderer.RhiDevice;
        bool rayQueries = renderer.DynamicLightingUsesRayQueries;
        if (!device.ShaderTarget.IsHlsl || device.Capabilities.BindlessTier < 1 ||
            device.Capabilities.ShaderModelMajor < 6 ||
            device.Capabilities.ShaderModelMajor == 6 && device.Capabilities.ShaderModelMinor < 6)
        {
            return;
        }

        IShaderCompiler compiler = renderer.Compiler ??
            throw new InvalidOperationException("A shader compiler is required.");
        IReadOnlyDictionary<string, string> defines = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [rayQueries ? "AIBOU_RAY_QUERY" : "AIBOU_COMPUTE_TRAVERSAL"] = "1"
        };
        ShaderCompileResult compute = PathTraceShader.Module.CompileShader(
            device, compiler, PathTraceShader.Entries.PathTraceCS, "AibouDynamicTransportCS", defines);
        RhiPipelineHandle pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = compute.Bytecode,
            EntryPoint = "PathTraceCS",
            RootConstant32BitCount = RootConstantWordCount,
            DebugName = "AibouDynamicTransportCSO"
        });
        ShaderCompileResult denoiseCompute = GiDenoiseShader.Module.CompileShader(
            device, compiler, GiDenoiseShader.Entries.GiDenoiseCS, "AibouGiDenoiseCS");
        RhiPipelineHandle denoisePipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = denoiseCompute.Bytecode,
            EntryPoint = "GiDenoiseCS",
            RootConstant32BitCount = DenoiseRootConstantWordCount,
            DebugName = "AibouGiDenoiseCSO"
        });

        Dispose();
        _device = device;
        _pipeline = pipeline;
        _denoisePipeline = denoisePipeline;
        _useRayQueries = rayQueries;
    }

    public void Execute(RenderGraphContext context)
    {
        if (!_pipeline.IsValid)
        {
            return;
        }

        int view = Math.Max(context.ViewIndex, 0);
        DynamicLightingRenderer? lighting = context.Scene.GetDynamicLighting(view);
        if (lighting is null)
        {
            return;
        }

        lighting.RefreshBoundScene(context.Renderer.DeformationProvider);
        PathScene scene = lighting.CurrentScene ??
            throw new InvalidOperationException("SetScene is required before attaching dynamic lighting to a rendered view.");
        if (_views[view] is not { } resources)
        {
            resources = new DynamicLightingGpuResources(
                context.Device,
                _useRayQueries
                    ? context.Device as IRhiRayTracingCapability
                    : null);
            _views[view] = resources;
        }

        resources.EnsureScene(
            context, lighting, scene, lighting.PointLights, lighting.SpotLights,
            lighting.SceneRevision, lighting.GeometryRevision);
        // TODO: Measure 1080p camera motion and disocclusion separately from steady-state
        // quarter-tile refresh; invalidating history changes both cost and convergence.
        bool resized = resources.EnsureHistory(context);
        bool cut = resized ||
            _resetVersions[view] != context.Scene.MotionHistoryResetVersion ||
            _lastFrames[view] + 1u != context.FrameIndex;
        DynamicPathTraceConstants constants = resources.BuildConstants(
            lighting,
            context.Scene.Camera,
            cut,
            unchecked((uint)context.FrameIndex * 0x9e3779b9u),
            checked((uint)context.FrameIndex),
            (uint)context.Renderer.Options.DebugView);
        constants.ResultIndex = context.Device.GetBindlessUavIndex(context.GetTexture(_hdr)).Index;
        constants.NormalDepthIndex = context.Device.GetBindlessIndex(context.GetTexture(_normalDepth)).Index;

        IRhiCommandList commandList = context.CommandList;
        resources.TransitionHistoryIfNeeded(commandList);
        commandList.SetPipeline(_pipeline);
        MemoryMarshal.Cast<DynamicPathTraceConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstantScratch);
        commandList.SetRootConstants(0u, _rootConstantScratch);
        uint groupsX = (constants.Width + GroupSize - 1u) / GroupSize;
        uint groupsY = (constants.Height + GroupSize - 1u) / GroupSize;
        commandList.Dispatch(groupsX, groupsY, 1u);

        if (_denoisePipeline.IsValid)
        {
            resources.TransitionOutputForDenoise(commandList);
            GiDenoiseShader.ConstantsData denoiseConstants = new()
            {
                Width = constants.Width,
                Height = constants.Height,
                InputIndex = resources.HistoryColorWriteSrvIndex,
                OutputIndex = constants.ResultIndex,
                NormalDepthIndex = constants.NormalDepthIndex,
                HistoryGeometryIndex = resources.HistoryGeometryWriteSrvIndex,
                StepSize = 1u,
                DebugMode = (uint)context.Renderer.Options.DebugView
            };
            commandList.SetPipeline(_denoisePipeline);
            MemoryMarshal.Cast<GiDenoiseShader.ConstantsData, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref denoiseConstants, 1)).CopyTo(_denoiseRootConstantScratch);
            commandList.SetRootConstants(0u, _denoiseRootConstantScratch);
            commandList.Dispatch(groupsX, groupsY, 1u);
        }

        resources.CompleteFrame(lighting, context.Scene.Camera);
        lighting.ReportGpuHistoryAvailable(resources.HistoryCount > 0u);
        lighting.ReportGpuResidentBytes(resources.ExplicitResidentBytes);
        _lastFrames[view] = context.FrameIndex;
        _resetVersions[view] = context.Scene.MotionHistoryResetVersion;
    }

    public void Dispose()
    {
        foreach (DynamicLightingGpuResources? resources in _views)
        {
            resources?.Dispose();
        }
        Array.Clear(_views);

        if (_device is { } device)
        {
            if (_pipeline.IsValid)
            {
                device.DestroyPipeline(_pipeline);
            }

            if (_denoisePipeline.IsValid)
            {
                device.DestroyPipeline(_denoisePipeline);
            }
        }

        _pipeline = RhiPipelineHandle.Invalid;
        _denoisePipeline = RhiPipelineHandle.Invalid;
        _device = null;
        _useRayQueries = false;
    }
}
