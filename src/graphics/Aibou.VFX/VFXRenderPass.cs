using System.Numerics;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Steps caller-owned simulations once per frame and draws their HDR output per screen view.</summary>
public sealed class VFXRenderPass : IRenderPass
{
    private readonly List<(GpuParticlePool Pool, RHIPipelineHandle Simulation, RHIPipelineHandle Sprites, VFXFrame Controls,
        VFXEmitterScalability? Scalability, RHIPipelineHandle DepthCollision, VFXDepthCollisionSettings? Collision,
        RHITextureHandle Texture)> _particles = [];
    private readonly List<(GpuVFXFluid Fluid, VFXFluidPipelines Pipelines, int Slice)> _fluids = [];
    private readonly List<(GpuVFXFluid Fluid, VFXFluidPipelines Pipelines, Vector3 BoundsMin, Vector3 BoundsMax,
        int StepCount, float Extinction, float DensityScale, float ShadowDistance)> _fluidVolumes = [];
    private readonly List<(RibbonTrail Trail, VFXRibbonRenderer Renderer, RHIPipelineHandle Pipeline,
        VFXEmitterScalability? Scalability, RHITextureHandle Texture)> _ribbons = [];
    private readonly List<(GpuParticlePool Pool, GpuVFXMesh Mesh, VFXMeshParticleRenderer Renderer,
        RHIPipelineHandle Pipeline, VFXEmitterScalability? Scalability)> _meshParticles = [];
    private readonly List<GpuParticleEventRouter> _routers = [];
    private RenderGraphResourceId _target;
    private RenderGraphResourceId _depth;
    private RenderGraphResourceId _normalDepth;
    private ulong _frame = ulong.MaxValue;
    private double _lastTime;

    /// <inheritdoc />
    public string Name => nameof(VFXRenderPass);
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Lighting;
    /// <inheritdoc />
    public int Order => 41; // Composite single-sample particles and fluids after the MSAA resolve.

    /// <summary>Registers a pool and its simulation pipeline, plus optional HDR sprite rendering.</summary>
    public void AddParticles(GpuParticlePool pool, RHIPipelineHandle simulation, RHIPipelineHandle sprites = default,
        VFXFrame controls = default, VFXEmitterScalability? scalability = null,
        RHIPipelineHandle depthCollision = default, VFXDepthCollisionSettings? collision = null,
        RHITextureHandle texture = default)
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
        _particles.Add((pool, simulation, sprites, controls, scalability, depthCollision, collision, texture));
    }

    /// <summary>Registers particles and returns a handle that removes this registration when disposed.</summary>
    public IDisposable RegisterParticles(GpuParticlePool pool, RHIPipelineHandle simulation,
        RHIPipelineHandle sprites = default, VFXFrame controls = default,
        VFXEmitterScalability? scalability = null, RHIPipelineHandle depthCollision = default,
        VFXDepthCollisionSettings? collision = null, RHITextureHandle texture = default)
    {
        AddParticles(pool, simulation, sprites, controls, scalability, depthCollision, collision, texture);
        var registration = _particles[^1];
        return new Registration(() => _particles.Remove(registration));
    }

    /// <summary>Registers a fluid. A valid Display pipeline composites the chosen slice.</summary>
    public void AddFluid(GpuVFXFluid fluid, VFXFluidPipelines pipelines, int slice = 0)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        ArgumentOutOfRangeException.ThrowIfNegative(slice);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slice, fluid.Depth);
        pipelines.ValidateFor(fluid.Descriptor.Kind, fluid.Descriptor.PressureIterations);
        _fluids.Add((fluid, pipelines, slice));
    }

    /// <summary>Registers a fluid and returns a handle that removes this registration when disposed.</summary>
    public IDisposable RegisterFluid(GpuVFXFluid fluid, VFXFluidPipelines pipelines, int slice = 0)
    {
        AddFluid(fluid, pipelines, slice);
        var registration = _fluids[^1];
        return new Registration(() => _fluids.Remove(registration));
    }

    /// <summary>Registers a 3D fluid for world-space volume raymarching into the HDR target.</summary>
    public void AddFluidVolume(GpuVFXFluid fluid, VFXFluidPipelines pipelines,
        Vector3 boundsMin, Vector3 boundsMax, int stepCount = 64, float extinction = 1f,
        float densityScale = 1f, float shadowDistance = 0.15f)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        VFXFluidVolumeRenderer.ValidateBoundsAndSteps(boundsMin, boundsMax, stepCount);
        if (fluid.Depth <= 1)
        {
            throw new ArgumentException("Volume rendering requires a fluid with Depth greater than one.", nameof(fluid));
        }
        pipelines.ValidateFor(fluid.Descriptor.Kind, fluid.Descriptor.PressureIterations);
        if (!pipelines.Volume.IsValid)
        {
            throw new ArgumentException("A fluid volume graphics pipeline is required.", nameof(pipelines));
        }
        if (!float.IsFinite(extinction) || extinction <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(extinction), "Extinction must be finite and positive.");
        }
        if (!float.IsFinite(densityScale) || densityScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(densityScale), "Density scale must be finite and positive.");
        }
        if (!float.IsFinite(shadowDistance) || shadowDistance < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(shadowDistance), "Shadow distance must be finite and non-negative.");
        }
        _fluidVolumes.Add((fluid, pipelines, boundsMin, boundsMax, stepCount, extinction, densityScale, shadowDistance));
    }

    /// <summary>Registers a 3D fluid volume and returns a handle that removes this registration when disposed.</summary>
    public IDisposable RegisterFluidVolume(GpuVFXFluid fluid, VFXFluidPipelines pipelines,
        Vector3 boundsMin, Vector3 boundsMax, int stepCount = 64, float extinction = 1f,
        float densityScale = 1f, float shadowDistance = 0.15f)
    {
        AddFluidVolume(fluid, pipelines, boundsMin, boundsMax, stepCount, extinction, densityScale, shadowDistance);
        var registration = _fluidVolumes[^1];
        return new Registration(() => _fluidVolumes.Remove(registration));
    }

    /// <summary>Registers an ordered camera-facing trail and its reusable GPU renderer.</summary>
    public void AddRibbon(RibbonTrail trail, VFXRibbonRenderer renderer, RHIPipelineHandle pipeline,
        VFXEmitterScalability? scalability = null, RHITextureHandle texture = default)
    {
        ArgumentNullException.ThrowIfNull(trail);
        ArgumentNullException.ThrowIfNull(renderer);
        if (!pipeline.IsValid)
        {
            throw new ArgumentException("A ribbon graphics pipeline is required.", nameof(pipeline));
        }
        _ribbons.Add((trail, renderer, pipeline, scalability, texture));
    }

    /// <summary>Registers a ribbon and returns a handle that removes this registration when disposed.</summary>
    public IDisposable RegisterRibbon(RibbonTrail trail, VFXRibbonRenderer renderer, RHIPipelineHandle pipeline,
        VFXEmitterScalability? scalability = null, RHITextureHandle texture = default)
    {
        AddRibbon(trail, renderer, pipeline, scalability, texture);
        var registration = _ribbons[^1];
        return new Registration(() => _ribbons.Remove(registration));
    }

    /// <summary>Registers an indexed mesh renderer driven by a GPU-resident particle pool.</summary>
    public void AddMeshParticles(GpuParticlePool pool, GpuVFXMesh mesh, VFXMeshParticleRenderer renderer,
        RHIPipelineHandle pipeline, VFXEmitterScalability? scalability = null)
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

    /// <summary>Registers mesh particles and returns a handle that removes this registration when disposed.</summary>
    public IDisposable RegisterMeshParticles(GpuParticlePool pool, GpuVFXMesh mesh,
        VFXMeshParticleRenderer renderer, RHIPipelineHandle pipeline,
        VFXEmitterScalability? scalability = null)
    {
        AddMeshParticles(pool, mesh, renderer, pipeline, scalability);
        var registration = _meshParticles[^1];
        return new Registration(() => _meshParticles.Remove(registration));
    }

    /// <summary>Captures source state before simulation and routes events before drawing.</summary>
    public void AddRouter(GpuParticleEventRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        _routers.Add(router);
    }

    /// <summary>Registers an event router and returns a handle that removes it when disposed.</summary>
    public IDisposable RegisterRouter(GpuParticleEventRouter router)
    {
        AddRouter(router);
        return new Registration(() => _routers.Remove(router));
    }

    /// <summary>Removes all registrations for a particle pool.</summary>
    public void RemoveParticles(GpuParticlePool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        _particles.RemoveAll(item => ReferenceEquals(item.Pool, pool));
    }

    /// <summary>Removes all registrations for a fluid.</summary>
    public void RemoveFluid(GpuVFXFluid fluid)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        _fluids.RemoveAll(item => ReferenceEquals(item.Fluid, fluid));
        _fluidVolumes.RemoveAll(item => ReferenceEquals(item.Fluid, fluid));
    }

    /// <summary>Removes all volumetric registrations for a fluid without affecting its slice registrations.</summary>
    public void RemoveFluidVolume(GpuVFXFluid fluid)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        _fluidVolumes.RemoveAll(item => ReferenceEquals(item.Fluid, fluid));
    }

    /// <summary>Removes all registrations for a router.</summary>
    public void RemoveRouter(GpuParticleEventRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        _routers.RemoveAll(item => ReferenceEquals(item, router));
    }

    /// <summary>Removes all registrations for a trail.</summary>
    public void RemoveRibbon(RibbonTrail trail)
    {
        ArgumentNullException.ThrowIfNull(trail);
        _ribbons.RemoveAll(item => ReferenceEquals(item.Trail, trail));
    }

    /// <summary>Removes all mesh-particle registrations using a pool.</summary>
    public void RemoveMeshParticles(GpuParticlePool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        _meshParticles.RemoveAll(item => ReferenceEquals(item.Pool, pool));
    }

    /// <summary>Removes every registered effect from this pass.</summary>
    public void Clear()
    {
        _particles.Clear();
        _fluids.Clear();
        _fluidVolumes.Clear();
        _routers.Clear();
        _ribbons.Clear();
        _meshParticles.Clear();
    }

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _target = builder.FindTexture("HdrColor");
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
        _depth = builder.FindTexture("SceneDepth");
        if (!_depth.IsValid)
        {
            _depth = builder.FindTexture("Depth");
        }
        if (_depth.IsValid)
        {
            builder.UseTexture(_depth, RHIResourceState.DepthRead);
        }
        _normalDepth = builder.FindTexture("NormalDepth");
        if (_normalDepth.IsValid
            && (_particles.Any(static p => p.Collision is not null) || _fluidVolumes.Count > 0))
        {
            builder.UseTexture(_normalDepth, RHIResourceState.ShaderResource);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext context)
    {
        if (_particles.Count == 0 && _fluids.Count == 0 && _fluidVolumes.Count == 0 && _routers.Count == 0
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
            foreach (var (pool, simulation, _, controls, scalability, depthCollision, collision, _) in _particles)
            {
                VFXScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                    context.Scene.Camera.ViewProjectionMatrix) ?? new VFXScalabilityResult(true, 0, 1f, 1f, 1, 0f);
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
                        VFXDepthCollisionFrame frame = new()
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
                router.Route(commands, new VFXFrame { Time = time, DeltaTime = dt });
            }
            foreach (var (fluid, pipelines, _) in _fluids)
            {
                fluid.Step(commands, in pipelines);
            }
            foreach (var (fluid, pipelines, _, _, _, _, _, _) in _fluidVolumes)
            {
                if (!_fluids.Any(item => ReferenceEquals(item.Fluid, fluid)))
                {
                    fluid.Step(commands, in pipelines);
                }
            }
            _lastTime = context.TotalTimeSeconds;
            _frame = context.FrameIndex;
        }

        uint width = context.RenderWidth;
        uint height = context.RenderHeight;
        RHITextureHandle depth = _depth.IsValid ? context.GetTexture(_depth) : RHITextureHandle.Invalid;
        commands.SetRenderTargets([context.GetTexture(_target)], depth);
        commands.SetViewport(new RHIViewport(0, 0, width, height));
        commands.SetScissor(new RHIScissorRect(0, 0, (int)width, (int)height));
        foreach (var (fluid, pipelines, slice) in _fluids)
        {
            if (pipelines.Display.IsValid)
            {
                fluid.Draw(commands, pipelines.Display, slice);
            }
        }
        VFXSceneLighting lighting = default;
        bool hasLitRenderers = _ribbons.Count > 0 || _meshParticles.Count > 0 || _fluidVolumes.Count > 0;
        for (int i = 0; i < _particles.Count && !hasLitRenderers; i++)
        {
            hasLitRenderers = _particles[i].Sprites.IsValid;
        }
        if (hasLitRenderers)
        {
            lighting = VFXSceneLighting.FromScene(context.Scene);
        }
        foreach (var (fluid, pipelines, boundsMin, boundsMax, steps, extinction, densityScale, shadowDistance) in _fluidVolumes)
        {
            fluid.DrawVolume(commands, pipelines.Volume, boundsMin, boundsMax,
                context.Scene.Camera.ViewProjectionMatrix, context.Scene.Camera.Position,
                context.Scene.Camera.Target - context.Scene.Camera.Position, lighting,
                width, height, _normalDepth.IsValid ? context.GetTexture(_normalDepth) : default,
                steps, extinction, densityScale, shadowDistance);
        }
        foreach (var (pool, _, sprites, _, scalability, _, _, texture) in _particles)
        {
            VFXScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VFXScalabilityResult(true, 0, 1f, 1f, 1, 0f);
            if (sprites.IsValid && result.IsVisible)
            {
                uint activeCount = (uint)Math.Clamp((int)(pool.Count * result.ParticleBudgetScale), 0, (int)pool.Count);
                pool.DrawSprites(commands, sprites, context.Scene.Camera.ViewProjectionMatrix, width, height,
                    activeCount: activeCount, sceneLighting: lighting, texture: texture);
            }
        }
        foreach (var (trail, renderer, pipeline, scalability, texture) in _ribbons)
        {
            VFXScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VFXScalabilityResult(true, 0, 1f, 1f, 1, 0f);
            if (result.IsVisible)
            {
                renderer.Draw(commands, trail, pipeline, context.Scene.Camera.ViewProjectionMatrix,
                    context.Scene.Camera.Position, lighting, result.RibbonSegmentStep, texture);
            }
        }
        foreach (var (pool, mesh, renderer, pipeline, scalability) in _meshParticles)
        {
            VFXScalabilityResult result = scalability?.Evaluate(context.Scene.Camera.Position,
                context.Scene.Camera.ViewProjectionMatrix) ?? new VFXScalabilityResult(true, 0, 1f, 1f, 1, 0f);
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

    private sealed class Registration(Action unregister) : IDisposable
    {
        private Action? _unregister = unregister;
        public void Dispose() => Interlocked.Exchange(ref _unregister, null)?.Invoke();
    }
}
