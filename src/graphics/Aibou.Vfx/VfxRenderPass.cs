using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Steps caller-owned simulations once per frame and draws their HDR output per screen view.</summary>
public sealed class VfxRenderPass : IRenderPass
{
    private readonly List<(GpuParticlePool Pool, RhiPipelineHandle Simulation, RhiPipelineHandle Sprites, VfxFrame Controls)> _particles = [];
    private readonly List<(GpuVfxFluid Fluid, VfxFluidPipelines Pipelines, int Slice)> _fluids = [];
    private readonly List<GpuParticleEventRouter> _routers = [];
    private RenderGraphResourceId _target;
    private ulong _frame = ulong.MaxValue;
    private double _lastTime;

    /// <inheritdoc />
    public string Name => nameof(VfxRenderPass);
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Lighting;
    /// <inheritdoc />
    public int Order => 41; // Composite single-sample particles and fluids after the MSAA resolve.

    /// <summary>Registers a pool and its simulation pipeline, plus optional HDR sprite rendering.</summary>
    public void AddParticles(GpuParticlePool pool, RhiPipelineHandle simulation, RhiPipelineHandle sprites = default,
        VfxFrame controls = default)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (!simulation.IsValid)
        {
            throw new ArgumentException("A particle simulation pipeline is required.", nameof(simulation));
        }
        _particles.Add((pool, simulation, sprites, controls));
    }

    /// <summary>Registers a fluid. A valid Display pipeline composites the chosen slice.</summary>
    public void AddFluid(GpuVfxFluid fluid, VfxFluidPipelines pipelines, int slice = 0)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        ArgumentOutOfRangeException.ThrowIfNegative(slice);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slice, fluid.Depth);
        pipelines.ValidateFor(fluid.Descriptor.Kind, fluid.Descriptor.PressureIterations);
        _fluids.Add((fluid, pipelines, slice));
    }

    /// <summary>Captures source state before simulation and routes events before drawing.</summary>
    public void AddRouter(GpuParticleEventRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        _routers.Add(router);
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _target = builder.FindTexture("HdrColor");
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        var commands = context.CommandList;
        if (_frame != context.FrameIndex)
        {
            float dt = _frame == ulong.MaxValue ? 1f / 60f : (float)Math.Max(0, context.TotalTimeSeconds - _lastTime);
            float time = (float)context.TotalTimeSeconds;
            foreach (var router in _routers)
            {
                router.Capture(commands);
            }
            foreach (var (pool, simulation, _, controls) in _particles)
            {
                pool.Dispatch(commands, simulation, controls with { Time = time, DeltaTime = dt });
            }
            foreach (var router in _routers)
            {
                router.Route(commands, new VfxFrame { Time = time, DeltaTime = dt });
            }
            foreach (var (fluid, pipelines, _) in _fluids)
            {
                fluid.Step(commands, in pipelines);
            }
            _lastTime = context.TotalTimeSeconds;
            _frame = context.FrameIndex;
        }

        uint width = context.RenderWidth;
        uint height = context.RenderHeight;
        commands.SetRenderTargets([context.GetTexture(_target)]);
        commands.SetViewport(new RhiViewport(0, 0, width, height));
        commands.SetScissor(new RhiScissorRect(0, 0, (int)width, (int)height));
        foreach (var (fluid, pipelines, slice) in _fluids)
        {
            if (pipelines.Display.IsValid)
            {
                fluid.Draw(commands, pipelines.Display, slice);
            }
        }
        foreach (var (pool, _, sprites, _) in _particles)
        {
            if (sprites.IsValid)
            {
                pool.DrawSprites(commands, sprites, context.Scene.Camera.ViewProjectionMatrix, width, height);
            }
        }
    }
}
