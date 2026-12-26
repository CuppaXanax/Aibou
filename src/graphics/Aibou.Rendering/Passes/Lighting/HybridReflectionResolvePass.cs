using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class HybridReflectionResolvePass : IRenderPass, IManagedPipelinePass
{
    private readonly ViewState[] _views = new ViewState[ScreenViewCollection.MaxViews + 1];
    private RenderGraphResourceId _trace, _depth, _motion, _hdr, _current, _previous, _surface, _geometry;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;

    private readonly record struct ViewState(ulong Frame, uint Width, uint Height, uint Reset,
        CameraProjectionType Projection, Aibou.Core.Math.WorldOrigin Origin, RhiTextureHandle Written);

    public string Name => nameof(HybridReflectionResolvePass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 23;

    internal void ResetHistory() => Array.Clear(_views);

    public void Setup(RenderGraphBuilder builder)
    {
        _trace = builder.FindTexture("ReflectionTrace");
        _depth = builder.FindTexture("NormalDepth");
        _motion = builder.FindTexture("MotionVectors");
        _hdr = builder.FindTexture("HdrColor");
        var desc = new RhiTextureDesc(builder.RenderWidth, builder.RenderHeight, RhiFormat.R16G16B16A16_Float,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.UnorderedAccess, DebugName: "ReflectionHistory");
        (_current, _previous) = builder.DeclareHistoryTexture("ReflectionHistory", desc);
        (_surface, _geometry) = builder.DeclareHistoryTexture("ReflectionSurface", desc with { DebugName = "ReflectionSurface" });
        builder.UseTexture(_trace, RhiResourceState.ShaderResource);
        builder.UseTexture(_depth, RhiResourceState.ShaderResource);
        builder.UseTexture(_motion, RhiResourceState.ShaderResource);
        builder.UseTexture(_previous, RhiResourceState.ShaderResource);
        builder.UseTexture(_geometry, RhiResourceState.ShaderResource);
        builder.UseTexture(_current, RhiResourceState.UnorderedAccess);
        builder.UseTexture(_surface, RhiResourceState.UnorderedAccess);
        builder.UseTexture(_hdr, RhiResourceState.UnorderedAccess);
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var cs = HybridReflectionResolveShader.Module.CompileShader(device, compiler,
            HybridReflectionResolveShader.Entries.ReflectionResolveCS, "AibouReflectionResolveCS");
        var pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "ReflectionResolveCS",
            DebugName = "ReflectionResolveCSO"
        });
        Dispose();
        _pipeline = pipeline;
        _device = device;
    }

    public void Execute(RenderGraphContext ctx)
    {
        var device = ctx.Device;
        ref var previous = ref _views[ctx.ViewIndex + 1];
        var current = new ViewState(ctx.FrameIndex, ctx.RenderWidth, ctx.RenderHeight,
            ctx.Scene.MotionHistoryResetVersion, ctx.Scene.Camera.ProjectionType, ctx.Scene.Origin, ctx.GetTexture(_current));
        bool reuse = ctx.Renderer.CurrentFrameMotionHistoryAvailable &&
            previous.Frame + 1 == current.Frame && previous.Width == current.Width && previous.Height == current.Height &&
            previous.Reset == current.Reset && previous.Projection == current.Projection &&
            previous.Origin == current.Origin && previous.Written == ctx.GetTexture(_previous);
        var constants = new HybridReflectionResolveShader.ConstantsData
        {
            Width = ctx.RenderWidth, Height = ctx.RenderHeight,
            TraceIndex = device.GetBindlessIndex(ctx.GetTexture(_trace)).Index,
            DepthIndex = device.GetBindlessIndex(ctx.GetTexture(_depth)).Index,
            MotionIndex = device.GetBindlessIndex(ctx.GetTexture(_motion)).Index,
            PreviousIndex = device.GetBindlessIndex(ctx.GetTexture(_previous)).Index,
            GeometryIndex = device.GetBindlessIndex(ctx.GetTexture(_geometry)).Index,
            CurrentIndex = device.GetBindlessUavIndex(ctx.GetTexture(_current)).Index,
            SurfaceIndex = device.GetBindlessUavIndex(ctx.GetTexture(_surface)).Index,
            HdrIndex = device.GetBindlessUavIndex(ctx.GetTexture(_hdr)).Index,
            Intensity = Math.Clamp(ctx.Renderer.Options.SsrIntensity, 0f, 1f),
            HistoryWeight = reuse ? 0.8f : 0f
        };
        ctx.CommandList.SetPipeline(_pipeline);
        ctx.CommandList.SetRootConstants(0, MemoryMarshal.Cast<HybridReflectionResolveShader.ConstantsData, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
        ctx.CommandList.Dispatch((ctx.RenderWidth + 7) / 8, (ctx.RenderHeight + 7) / 8, 1);
        previous = current;
    }

    public void Dispose()
    {
        if (_device is { } device)
        {
            device.DestroyPipeline(_pipeline);
            ResetHistory();
            _device = null;
        }
    }
}
