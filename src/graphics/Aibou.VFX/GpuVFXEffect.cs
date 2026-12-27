using Aibou.RHI;

namespace Aibou.VFX;

/// <summary>Owns effect resources and registrations, and optionally owns their GPU pipelines.</summary>
/// <remarks>
/// Resource ownership is always exclusive. Pipeline ownership is exclusive by default, or shared when
/// constructed with <c>ownsPipelines: false</c>. Dispose after commands recorded for the effect have completed.
/// </remarks>
public sealed class GpuVFXEffect : IDisposable
{
    private readonly VFXRenderPass _pass;
    private readonly IRHIDevice _device;
    private readonly bool _ownsPipelines;
    private readonly List<IDisposable> _registrations = [];
    private readonly List<IDisposable> _resources = [];
    private readonly HashSet<RHIPipelineHandle> _pipelines = [];
    private bool _disposed;

    /// <summary>Creates an effect owner with exclusive ownership of its pipelines.</summary>
    public GpuVFXEffect(VFXRenderPass pass, IRHIDevice device)
        : this(pass, device, ownsPipelines: true)
    {
    }

    /// <summary>Creates an owner for effect registrations and resources, optionally sharing pipeline handles.</summary>
    /// <param name="pass">The render pass receiving this effect's registrations.</param>
    /// <param name="device">The device owning effect resources and optionally its pipelines.</param>
    /// <param name="ownsPipelines">
    /// When <see langword="true"/>, this effect exclusively owns every pipeline passed to its Add methods
    /// and destroys those pipelines on disposal. Set to <see langword="false"/> when pipelines are shared
    /// or cached; in that case their external owner must keep them alive until all users finish.
    /// </param>
    /// <remarks>
    /// Pool, mesh, renderer, and router resources registered through this owner remain exclusive to it,
    /// regardless of pipeline ownership.
    /// </remarks>
    public GpuVFXEffect(VFXRenderPass pass, IRHIDevice device, bool ownsPipelines)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(device);
        _pass = pass;
        _device = device;
        _ownsPipelines = ownsPipelines;
    }

    /// <summary>Takes ownership of a particle pool and registers it with its simulation and optional draw pipelines.</summary>
    public void AddParticles(GpuParticlePool pool, RHIPipelineHandle simulation,
        RHIPipelineHandle sprites = default, VFXFrame controls = default,
        VFXEmitterScalability? scalability = null, RHIPipelineHandle depthCollision = default,
        VFXDepthCollisionSettings? collision = null, RHITextureHandle texture = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterParticles(pool, simulation, sprites, controls,
            scalability, depthCollision, collision, texture));
        _resources.Add(pool);
        OwnPipeline(simulation);
        OwnPipeline(sprites);
        OwnPipeline(depthCollision);
    }

    /// <summary>Takes ownership of a fluid and registers it with its simulation and optional display pipelines.</summary>
    public void AddFluid(GpuVFXFluid fluid, VFXFluidPipelines pipelines, int slice = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterFluid(fluid, pipelines, slice));
        _resources.Add(fluid);
        OwnPipeline(pipelines.Splat);
        OwnPipeline(pipelines.AdvectVelocity);
        OwnPipeline(pipelines.Divergence);
        OwnPipeline(pipelines.PressureJacobi);
        OwnPipeline(pipelines.Project);
        OwnPipeline(pipelines.AdvectField);
        OwnPipeline(pipelines.RippleStep);
        OwnPipeline(pipelines.Display);
        OwnPipeline(pipelines.Volume);
    }

    /// <summary>Takes ownership of a 3D fluid and registers its volume raymarching and simulation pipelines.</summary>
    public void AddFluidVolume(GpuVFXFluid fluid, VFXFluidPipelines pipelines,
        System.Numerics.Vector3 boundsMin, System.Numerics.Vector3 boundsMax, int stepCount = 64,
        float extinction = 1f, float densityScale = 1f, float shadowDistance = 0.15f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterFluidVolume(fluid, pipelines, boundsMin, boundsMax,
            stepCount, extinction, densityScale, shadowDistance));
        _resources.Add(fluid);
        OwnPipeline(pipelines.Splat);
        OwnPipeline(pipelines.AdvectVelocity);
        OwnPipeline(pipelines.Divergence);
        OwnPipeline(pipelines.PressureJacobi);
        OwnPipeline(pipelines.Project);
        OwnPipeline(pipelines.AdvectField);
        OwnPipeline(pipelines.RippleStep);
        OwnPipeline(pipelines.Volume);
    }

    /// <summary>Takes ownership of a ribbon renderer and registers it with a graphics pipeline.</summary>
    public void AddRibbon(RibbonTrail trail, VFXRibbonRenderer renderer, RHIPipelineHandle pipeline,
        VFXEmitterScalability? scalability = null, RHITextureHandle texture = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterRibbon(trail, renderer, pipeline, scalability, texture));
        _resources.Add(renderer);
        OwnPipeline(pipeline);
    }

    /// <summary>Takes ownership of a particle pool and mesh and registers them with a renderer and graphics pipeline.</summary>
    public void AddMeshParticles(GpuParticlePool pool, GpuVFXMesh mesh,
        VFXMeshParticleRenderer renderer, RHIPipelineHandle pipeline,
        VFXEmitterScalability? scalability = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterMeshParticles(pool, mesh, renderer, pipeline, scalability));
        _resources.Add(pool);
        _resources.Add(mesh);
        OwnPipeline(pipeline);
    }

    /// <summary>Registers and takes ownership of an event router.</summary>
    public void AddRouter(GpuParticleEventRouter router)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterRouter(router));
        _resources.Add(router);
    }

    /// <summary>Unregisters all effects, releases owned resources, then destroys owned pipelines.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        for (int i = _registrations.Count - 1; i >= 0; i--)
        {
            _registrations[i].Dispose();
        }
        _registrations.Clear();
        for (int i = _resources.Count - 1; i >= 0; i--)
        {
            _resources[i].Dispose();
        }
        _resources.Clear();
        if (_ownsPipelines)
        {
            foreach (RHIPipelineHandle pipeline in _pipelines)
            {
                _device.DestroyPipeline(pipeline);
            }
        }
        _pipelines.Clear();
    }

    private void OwnPipeline(RHIPipelineHandle pipeline)
    {
        if (_ownsPipelines && pipeline.IsValid)
        {
            _pipelines.Add(pipeline);
        }
    }
}
