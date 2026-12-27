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
    private const uint ComputeUav0 = 5u;
    private const int RootConstantWordCount = 36;
    private const int CacheResolveRootConstantWordCount = 8;
    private const int DenoiseRootConstantWordCount = 8;
    private readonly DynamicLightingGpuResources?[] _views = new DynamicLightingGpuResources?[RenderScene.MaxViews];
    private readonly uint[] _resetVersions = new uint[RenderScene.MaxViews];
    private readonly ulong[] _lastFrames = new ulong[RenderScene.MaxViews];
    private readonly uint[] _rootConstantScratch = new uint[RootConstantWordCount];
    private readonly uint[] _cacheResolveRootConstantScratch = new uint[CacheResolveRootConstantWordCount];
    private readonly uint[] _denoiseRootConstantScratch = new uint[DenoiseRootConstantWordCount];
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _motion;
    private RenderGraphResourceId _hdr;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;
    private RhiPipelineHandle _cacheResolvePipeline;
    private RhiPipelineHandle _denoisePipeline;
    private RhiPipelineHandle _hybridResolvePipeline;
    private bool _useRayQueries;

    public string Name => nameof(DynamicLightingPass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 23;

    public void Setup(RenderGraphBuilder builder)
    {
        _normalDepth = builder.FindTexture("NormalDepth");
        _motion = builder.FindTexture("MotionVectors");
        builder.UseTexture(_motion, RhiResourceState.ShaderResource);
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
        bool hybrid = renderer.Options.HybridLighting is not null;
        ShaderCompileResult compute = (hybrid ? WavefrontShader.Module : PathTraceShader.Module).CompileShader(
            device, compiler, hybrid ? WavefrontShader.Entries.WavefrontCS : PathTraceShader.Entries.PathTraceCS, "AibouDynamicTransportCS", defines);
        RhiPipelineHandle pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = compute.Bytecode,
            EntryPoint = hybrid ? "WavefrontCS" : "PathTraceCS",
            RootConstant32BitCount = RootConstantWordCount,
            DebugName = "AibouDynamicTransportCSO"
        });
        ShaderCompileResult cacheResolveCompute = RadianceCacheResolveShader.Module.CompileShader(
            device, compiler, RadianceCacheResolveShader.Entries.RadianceCacheResolveCS, "AibouRadianceCacheResolveCS");
        RhiPipelineHandle cacheResolvePipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cacheResolveCompute.Bytecode,
            EntryPoint = "RadianceCacheResolveCS",
            RootConstant32BitCount = CacheResolveRootConstantWordCount,
            DebugName = "AibouRadianceCacheResolveCSO"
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
        RhiPipelineHandle hybridResolvePipeline = RhiPipelineHandle.Invalid;
        if (hybrid)
        {
            ShaderCompileResult resolveCompute = HybridGiResolveShader.Module.CompileShader(
                device, compiler, HybridGiResolveShader.Entries.HybridGiResolveCS, "AibouHybridGiResolveCS");
            hybridResolvePipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = resolveCompute.Bytecode,
                EntryPoint = "HybridGiResolveCS",
                RootConstant32BitCount = DenoiseRootConstantWordCount,
                DebugName = "AibouHybridGiResolveCSO"
            });
        }

        Dispose();
        _device = device;
        _pipeline = pipeline;
        _cacheResolvePipeline = cacheResolvePipeline;
        _denoisePipeline = denoisePipeline;
        _hybridResolvePipeline = hybridResolvePipeline;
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

        lighting.RefreshBoundScene(context.Renderer.DeformationProvider, context.Renderer.Materials);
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
        bool resized = resources.EnsureHistory(context);
        bool cut = resized ||
            _resetVersions[view] != context.Scene.MotionHistoryResetVersion ||
            _lastFrames[view] + 1u != context.FrameIndex;
        DynamicPathTraceConstants constants = resources.BuildConstants(
            lighting,
            context.Scene.Camera,
            cut,
            checked((uint)context.FrameIndex),
            (uint)context.Renderer.Options.DebugView);
        constants.ResultIndex = context.Device.GetBindlessUavIndex(context.GetTexture(_hdr)).Index;
        constants.NormalDepthIndex = context.Device.GetBindlessIndex(context.GetTexture(_normalDepth)).Index;

        IRhiCommandList commandList = context.CommandList;
        resources.TransitionHistoryIfNeeded(commandList);
        if (context.Renderer.Options.HybridLighting is not null)
        {
            DispatchHybrid(context, resources, constants, cut);
        }
        else
        {
            DispatchReference(context, resources, constants, cut);
        }

        resources.CompleteFrame(lighting);
        lighting.ReportGpuHistoryAvailable(resources.HistoryCount > 0u);
        lighting.ReportGpuResidentBytes(resources.ExplicitResidentBytes);
        _lastFrames[view] = context.FrameIndex;
        _resetVersions[view] = context.Scene.MotionHistoryResetVersion;
    }

    private void DispatchHybrid(
        RenderGraphContext context,
        DynamicLightingGpuResources resources,
        DynamicPathTraceConstants constants,
        bool cut)
    {
        IRhiCommandList commands = context.CommandList;
        uint hdr = constants.ResultIndex;
        constants.MotionIndex = context.Device.GetBindlessIndex(context.GetTexture(_motion)).Index;
        resources.PrepareRadianceCacheForTrace(commands, cut);
        if (resources.RadianceCacheClaimsBuffer.IsValid)
        {
            commands.SetUnorderedAccessBuffer(ComputeUav0, resources.RadianceCacheClaimsBuffer);
        }
        commands.SetPipeline(_pipeline);
        for (uint wave = 0; wave < constants.MaxBounces; wave++)
        {
            resources.PrepareWave(commands, ref constants, wave);
            MemoryMarshal.Cast<DynamicPathTraceConstants, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstantScratch);
            commands.SetRootConstants(0u, _rootConstantScratch);
            commands.Dispatch((constants.Width + 7) / 8, (constants.Height + 7) / 8, 1u);
        }

        if (_cacheResolvePipeline.IsValid && resources.RadianceCacheClaimsBuffer.IsValid)
        {
            resources.PrepareRadianceCacheForResolve(commands);
            RadianceCacheResolveShader.ConstantsData cacheConstants =
                resources.BuildRadianceCacheResolveConstants(checked((uint)context.FrameIndex));
            commands.SetPipeline(_cacheResolvePipeline);
            commands.SetUnorderedAccessBuffer(ComputeUav0, resources.RadianceCacheClaimsBuffer);
            MemoryMarshal.Cast<RadianceCacheResolveShader.ConstantsData, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref cacheConstants, 1)).CopyTo(_cacheResolveRootConstantScratch);
            commands.SetRootConstants(0u, _cacheResolveRootConstantScratch);
            commands.Dispatch(8u, 8u, 1u);
            resources.CompleteRadianceCacheResolve(commands);
        }

        resources.TransitionOutputForDenoise(commands);
        uint colorIndex = resources.HistoryColorWriteSrvIndex;
        uint geometryIndex = resources.HistoryGeometryWriteSrvIndex;
        for (int pass = 0; pass < 3; pass++)
        {
            GiDenoiseShader.ConstantsData denoise = new()
            {
                Width = constants.Width,
                Height = constants.Height,
                InputIndex = colorIndex,
                OutputIndex = resources.HybridDenoiseDescriptor(commands, pass & 1, write: true),
                NormalDepthIndex = geometryIndex,
                HistoryGeometryIndex = geometryIndex,
                StepSize = 1u << pass,
                GeometryHasDepth = 1u
            };
            commands.SetPipeline(_denoisePipeline);
            MemoryMarshal.Cast<GiDenoiseShader.ConstantsData, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref denoise, 1)).CopyTo(_denoiseRootConstantScratch);
            commands.SetRootConstants(0u, _denoiseRootConstantScratch);
            commands.Dispatch((constants.Width + 7) / 8, (constants.Height + 7) / 8, 1u);
            colorIndex = resources.HybridDenoiseDescriptor(commands, pass & 1, write: false);
        }

        HybridGiResolveShader.ConstantsData resolve = new()
        {
            Width = constants.Width,
            Height = constants.Height,
            RasterWidth = context.RenderWidth,
            RasterHeight = context.RenderHeight,
            ColorIndex = colorIndex,
            GeometryIndex = geometryIndex,
            NormalDepthIndex = constants.NormalDepthIndex,
            HdrIndex = hdr
        };
        commands.SetPipeline(_hybridResolvePipeline);
        MemoryMarshal.Cast<HybridGiResolveShader.ConstantsData, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref resolve, 1)).CopyTo(_denoiseRootConstantScratch);
        commands.SetRootConstants(0u, _denoiseRootConstantScratch);
        commands.Dispatch((context.RenderWidth + 7) / 8, (context.RenderHeight + 7) / 8, 1u);
    }

    private void DispatchReference(RenderGraphContext context, DynamicLightingGpuResources resources, DynamicPathTraceConstants constants, bool cut)
    {
        IRhiCommandList commandList = context.CommandList;
        resources.PrepareRadianceCacheForTrace(commandList, cut);
        commandList.SetPipeline(_pipeline);
        if (resources.RadianceCacheClaimsBuffer.IsValid)
        {
            commandList.SetUnorderedAccessBuffer(ComputeUav0, resources.RadianceCacheClaimsBuffer);
        }

        MemoryMarshal.Cast<DynamicPathTraceConstants, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)).CopyTo(_rootConstantScratch);
        commandList.SetRootConstants(0u, _rootConstantScratch);
        uint groupsX = (constants.Width + GroupSize - 1u) / GroupSize;
        uint groupsY = (constants.Height + GroupSize - 1u) / GroupSize;
        commandList.Dispatch(groupsX, groupsY, 1u);

        if (_cacheResolvePipeline.IsValid && resources.RadianceCacheClaimsBuffer.IsValid)
        {
            resources.PrepareRadianceCacheForResolve(commandList);
            RadianceCacheResolveShader.ConstantsData resolveConstants =
                resources.BuildRadianceCacheResolveConstants(checked((uint)context.FrameIndex));
            commandList.SetPipeline(_cacheResolvePipeline);
            commandList.SetUnorderedAccessBuffer(ComputeUav0, resources.RadianceCacheClaimsBuffer);
            MemoryMarshal.Cast<RadianceCacheResolveShader.ConstantsData, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref resolveConstants, 1)).CopyTo(_cacheResolveRootConstantScratch);
            commandList.SetRootConstants(0u, _cacheResolveRootConstantScratch);
            // 128x128 entries / 16x16 threads per group = 8x8 groups (1 deterministic writer per entry).
            commandList.Dispatch(8u, 8u, 1u);
            resources.CompleteRadianceCacheResolve(commandList);
        }

        if (_denoisePipeline.IsValid && context.Renderer.Options.DebugView == default)
        {
            resources.TransitionOutputForDenoise(commandList);
            GiDenoiseShader.ConstantsData denoiseConstants = new()
            {
                Width = constants.Width,
                Height = constants.Height,
                InputIndex = resources.HistoryColorWriteSrvIndex,
                NormalDepthIndex = constants.NormalDepthIndex,
                HistoryGeometryIndex = resources.HistoryGeometryWriteSrvIndex
            };
            commandList.SetPipeline(_denoisePipeline);
            // Keep the unfiltered history for reprojection; only the final pass touches the raster target.
            for (int pass = 0; pass < 3; pass++)
            {
                denoiseConstants.StepSize = 1u << pass;
                denoiseConstants.OutputIndex = pass == 2
                    ? constants.ResultIndex : resources.FilterDescriptor(commandList, pass, write: true);
                MemoryMarshal.Cast<GiDenoiseShader.ConstantsData, uint>(
                    MemoryMarshal.CreateReadOnlySpan(ref denoiseConstants, 1)).CopyTo(_denoiseRootConstantScratch);
                commandList.SetRootConstants(0u, _denoiseRootConstantScratch);
                commandList.Dispatch(groupsX, groupsY, 1u);
                if (pass < 2)
                {
                    denoiseConstants.InputIndex = resources.FilterDescriptor(commandList, pass, write: false);
                }
            }
        }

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

            if (_cacheResolvePipeline.IsValid)
            {
                device.DestroyPipeline(_cacheResolvePipeline);
            }

            if (_denoisePipeline.IsValid)
            {
                device.DestroyPipeline(_denoisePipeline);
            }
            if (_hybridResolvePipeline.IsValid)
            {
                device.DestroyPipeline(_hybridResolvePipeline);
            }
        }

        _pipeline = RhiPipelineHandle.Invalid;
        _cacheResolvePipeline = RhiPipelineHandle.Invalid;
        _denoisePipeline = RhiPipelineHandle.Invalid;
        _hybridResolvePipeline = RhiPipelineHandle.Invalid;
        _device = null;
        _useRayQueries = false;
    }
}
