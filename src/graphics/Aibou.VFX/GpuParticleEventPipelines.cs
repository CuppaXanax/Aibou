using Aibou.RHI;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.VFX;

/// <summary>Caller-owned compute pipelines for the standalone GPU particle event routing stages.</summary>
public readonly record struct GpuParticleEventPipelines(
    RHIPipelineHandle Reset,
    RHIPipelineHandle Capture,
    RHIPipelineHandle Generate,
    RHIPipelineHandle CollectFree,
    RHIPipelineHandle PrepareDispatch,
    RHIPipelineHandle Spawn)
{
    /// <summary>Resolves all six standalone compute pipelines using a caller-supplied pipeline factory.</summary>
    public static GpuParticleEventPipelines Bind(
        Func<GeneratedShaderModule, ShaderProgramReference, RHIPipelineHandle> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var pipelines = new GpuParticleEventPipelines(
            resolve(VFXShaders.EventReset, VFXShaders.EventResetPass),
            resolve(VFXShaders.EventCapture, VFXShaders.EventCapturePass),
            resolve(VFXShaders.EventGenerate, VFXShaders.EventGeneratePass),
            resolve(VFXShaders.EventCollectFree, VFXShaders.EventCollectFreePass),
            resolve(VFXShaders.EventPrepareDispatch, VFXShaders.EventPrepareDispatchPass),
            resolve(VFXShaders.EventSpawn, VFXShaders.EventSpawnPass));
        pipelines.Validate();
        return pipelines;
    }

    /// <summary>Destroys all valid compute pipelines owned by this set on <paramref name="device"/>.</summary>
    public void Destroy(IRHIDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (Spawn.IsValid) { device.DestroyPipeline(Spawn); }
        if (PrepareDispatch.IsValid) { device.DestroyPipeline(PrepareDispatch); }
        if (CollectFree.IsValid) { device.DestroyPipeline(CollectFree); }
        if (Generate.IsValid) { device.DestroyPipeline(Generate); }
        if (Capture.IsValid) { device.DestroyPipeline(Capture); }
        if (Reset.IsValid) { device.DestroyPipeline(Reset); }
    }

    internal void Validate()
    {
        if (!Reset.IsValid) { throw new InvalidOperationException("Missing GPU particle event Reset pipeline."); }
        if (!Capture.IsValid) { throw new InvalidOperationException("Missing GPU particle event Capture pipeline."); }
        if (!Generate.IsValid) { throw new InvalidOperationException("Missing GPU particle event Generate pipeline."); }
        if (!CollectFree.IsValid) { throw new InvalidOperationException("Missing GPU particle event CollectFree pipeline."); }
        if (!PrepareDispatch.IsValid) { throw new InvalidOperationException("Missing GPU particle event PrepareDispatch pipeline."); }
        if (!Spawn.IsValid) { throw new InvalidOperationException("Missing GPU particle event Spawn pipeline."); }
    }
}
