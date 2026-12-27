using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Owns GPU VFX resources, their pipelines, and registrations in a render pass.</summary>
/// <remarks>Dispose after commands recorded for the effect have completed on the GPU.</remarks>
public sealed class GpuVfxEffect : IDisposable
{
    private readonly VfxRenderPass _pass;
    private readonly IRhiDevice _device;
    private readonly List<IDisposable> _registrations = [];
    private readonly List<IDisposable> _resources = [];
    private readonly HashSet<RhiPipelineHandle> _pipelines = [];
    private bool _disposed;

    /// <summary>Creates an owner for registrations and resources on the specified device.</summary>
    public GpuVfxEffect(VfxRenderPass pass, IRhiDevice device)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(device);
        _pass = pass;
        _device = device;
    }

    /// <summary>Registers and takes ownership of a particle pool and its valid pipelines.</summary>
    public void AddParticles(GpuParticlePool pool, RhiPipelineHandle simulation,
        RhiPipelineHandle sprites = default, VfxFrame controls = default,
        VfxEmitterScalability? scalability = null, RhiPipelineHandle depthCollision = default,
        VfxDepthCollisionSettings? collision = null, RhiTextureHandle texture = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterParticles(pool, simulation, sprites, controls,
            scalability, depthCollision, collision, texture));
        _resources.Add(pool);
        OwnPipeline(simulation);
        OwnPipeline(sprites);
        OwnPipeline(depthCollision);
    }

    /// <summary>Registers and takes ownership of a fluid and its valid pipelines.</summary>
    public void AddFluid(GpuVfxFluid fluid, VfxFluidPipelines pipelines, int slice = 0)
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
    }

    /// <summary>Registers and takes ownership of a ribbon renderer and its graphics pipeline.</summary>
    public void AddRibbon(RibbonTrail trail, VfxRibbonRenderer renderer, RhiPipelineHandle pipeline,
        VfxEmitterScalability? scalability = null, RhiTextureHandle texture = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _registrations.Add(_pass.RegisterRibbon(trail, renderer, pipeline, scalability, texture));
        _resources.Add(renderer);
        OwnPipeline(pipeline);
    }

    /// <summary>Registers and takes ownership of a particle pool, mesh and graphics pipeline.</summary>
    public void AddMeshParticles(GpuParticlePool pool, GpuVfxMesh mesh,
        VfxMeshParticleRenderer renderer, RhiPipelineHandle pipeline,
        VfxEmitterScalability? scalability = null)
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
        foreach (RhiPipelineHandle pipeline in _pipelines)
        {
            _device.DestroyPipeline(pipeline);
        }
        _pipelines.Clear();
    }

    private void OwnPipeline(RhiPipelineHandle pipeline)
    {
        if (pipeline.IsValid)
        {
            _pipelines.Add(pipeline);
        }
    }
}
