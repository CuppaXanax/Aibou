using System.Numerics;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Steps caller-owned simulations once per frame and draws their HDR output per screen view.</summary>
public sealed class VfxRenderPass : IRenderPass
{
    private readonly List<(GpuParticlePool Pool, RhiPipelineHandle Simulation, RhiPipelineHandle Sprites, VfxFrame Controls,
        VfxEmitterScalability? Scalability, RhiPipelineHandle DepthCollision, VfxDepthCollisionSettings? Collision)> _particles = [];
    private readonly List<(GpuVfxFluid Fluid, VfxFluidPipelines Pipelines, int Slice)> _fluids = [];
    private readonly List<(RibbonTrail Trail, VfxRibbonRenderer Renderer, RhiPipelineHandle Pipeline,
        VfxEmitterScalability? Scalability)> _ribbons = [];
    private readonly List<(GpuParticlePool Pool, GpuVfxMesh Mesh, VfxMeshParticleRenderer Renderer,
        RhiPipelineHandle Pipeline, VfxEmitterScalability? Scalability)> _meshParticles = [];
    private readonly List<GpuParticleEventRouter> _routers = [];
    private RenderGraphResourceId _target;
    private RenderGraphResourceId _normalDepth;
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
        VfxFrame controls = default, VfxEmitterScalability? scalability = null,
        RhiPipelineHandle depthCollision = default, VfxDepthCollisionSettings? collision = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (!simulation.IsValid)
        {
            throw new ArgumentException("A particle simulation pipeline is required.", nameof(simulation));
        }
        if (collision is not null && !depthCollision.IsValid)
        {
            throw new ArgumentException("A depth-collision pipeline is required when collision is enabled.", nameof(depthCollision));
        }
        _particles.Add((pool, simulation, sprites, controls, scalability, depthCollision, collision));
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

    /// <summary>Registers an ordered camera-facing trail and its reusable GPU renderer.</summary>
    public void AddRibbon(RibbonTrail trail, VfxRibbonRenderer renderer, RhiPipelineHandle pipeline,
        VfxEmitterScalability? scalability = null)
    {
        ArgumentNullException.ThrowIfNull(trail);
        ArgumentNullException.ThrowIfNull(renderer);
        if (!pipeline.IsValid)
        {
            throw new ArgumentException("A ribbon graphics pipeline is required.", nameof(pipeline));
        }
        _ribbons.Add((trail, renderer, pipeline, scalability));
    }

    /// <summary>Registers an indexed mesh renderer driven by a GPU-resident particle pool.</summary>
    public void AddMeshParticles(GpuParticlePool pool, GpuVfxMesh mesh, VfxMeshParticleRenderer renderer,
        RhiPipelineHandle pipeline, VfxEmitterScalability? scalability = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(renderer);
        if (!pipeline.IsValid)
        {
            throw new ArgumentException("A mesh-particle graphics pipeline is required.", nameof(pipeline));
        }
        _meshParticles.Add((pool, mesh, renderer, pipeline, scalability));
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
        _normalDepth = builder.FindTexture("NormalDepth");
        if (_normalDepth.IsValid && _particles.Any(static p => p.Collision is not null))
        {
            builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        if (_particles.Count == 0 && _fluids.Count == 0 && _routers.Count == 0
            && _ribbons.Count == 0 && _meshParticles.Count == 0)
        {
            return;
        }

        var commands = context.CommandList;
        if (_frame != context.FrameIndex)
        {
            float dt = _frame == ulong.MaxValue ? 1f / 60f : (float)Math.Max(0, context.TotalTimeSeconds - _lastTime);
            float time = (float)context.TotalTimeSeconds;
            foreach (var router in _routers)
            {
                router.Capture(commands);
            }
            foreach (var (pool, simulation, _, controls, scalability, depthCollision, collision) in _particles)
            {
                VfxScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                    context.Scene.Camera.ViewProjectionMatrix) ?? new VfxScalabilityResult(true, 0, 1f, 1f, 1, 0f);
                if (result.IsVisible)
                {
                    uint activeCount = (uint)Math.Clamp((int)(pool.Count * result.ParticleBudgetScale), 0, (int)pool.Count);
                    pool.Dispatch(commands, simulation, controls with { Time = time, DeltaTime = dt }, activeCount);
                    if (collision is not null && depthCollision.IsValid
                        && _normalDepth.IsValid)
                    {
                        Matrix4x4 vp = context.Scene.Camera.ViewProjectionMatrix;
                        Vector3 forward = context.Scene.Camera.Target - context.Scene.Camera.Position;
                        forward = forward.LengthSquared() > 1e-8f ? Vector3.Normalize(forward) : -Vector3.UnitZ;
                        VfxDepthCollisionFrame frame = new()
                        {
                            ViewX = new Float4(vp.M11, vp.M21, vp.M31, vp.M41),
                            ViewY = new Float4(vp.M12, vp.M22, vp.M32, vp.M42),
                            ViewZ = new Float4(vp.M13, vp.M23, vp.M33, vp.M43),
                            ViewW = new Float4(vp.M14, vp.M24, vp.M34, vp.M44),
                            CameraPositionThickness = Pack(context.Scene.Camera.Position,
                                MathF.Max(0f, float.IsFinite(collision.SurfaceThickness) ? collision.SurfaceThickness : 0f)),
                            CameraForwardRestitution = Pack(forward,
                                Math.Clamp(float.IsFinite(collision.Restitution) ? collision.Restitution : 0.5f, 0f, 1f)),
                            FrictionAndPad = new Float4(
                                Math.Clamp(float.IsFinite(collision.Friction) ? collision.Friction : 0f, 0f, 1f), 0f, 0f, 0f),
                            DimensionsCount = new UInt4(context.RenderWidth, context.RenderHeight, activeCount, 0)
                        };
                        pool.DispatchDepthCollision(commands, depthCollision, in frame,
                            context.GetTexture(_normalDepth));
                    }
                }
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
        VfxSceneLighting lighting = default;
        bool hasLitRenderers = _ribbons.Count > 0 || _meshParticles.Count > 0;
        for (int i = 0; i < _particles.Count && !hasLitRenderers; i++)
        {
            hasLitRenderers = _particles[i].Sprites.IsValid;
        }
        if (hasLitRenderers)
        {
            lighting = VfxSceneLighting.FromScene(context.Scene);
        }
        foreach (var (pool, _, sprites, _, scalability, _, _) in _particles)
        {
            VfxScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VfxScalabilityResult(true, 0, 1f, 1f, 1, 0f);
            if (sprites.IsValid && result.IsVisible)
            {
                uint activeCount = (uint)Math.Clamp((int)(pool.Count * result.ParticleBudgetScale), 0, (int)pool.Count);
                pool.DrawSprites(commands, sprites, context.Scene.Camera.ViewProjectionMatrix, width, height,
                    activeCount: activeCount, sceneLighting: lighting);
            }
        }
        foreach (var (trail, renderer, pipeline, scalability) in _ribbons)
        {
            VfxScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VfxScalabilityResult(true, 0, 1f, 1f, 1, 0f);
            if (result.IsVisible)
            {
                renderer.Draw(commands, trail, pipeline, context.Scene.Camera.ViewProjectionMatrix,
                    context.Scene.Camera.Position, lighting, result.RibbonSegmentStep);
            }
        }
        foreach (var (pool, mesh, renderer, pipeline, scalability) in _meshParticles)
        {
            VfxScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VfxScalabilityResult(true, 0, 1f, 1f, 1, 0f);
            if (result.IsVisible)
            {
                uint activeCount = (uint)Math.Clamp((int)(pool.Count * result.ParticleBudgetScale), 0, (int)pool.Count);
                renderer.Draw(commands, pool, mesh, pipeline, context.Scene.Camera.ViewProjectionMatrix,
                    lighting, activeCount, context.Scene.Camera.Position);
            }
        }
    }

    private static Float4 Pack(Vector3 value, float w) =>
        new(new Float3(value.X, value.Y, value.Z), w);
}
