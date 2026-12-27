using Aibou.RHI;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>
/// Exposes the generated shader modules for built-in <see cref="Aibou.VFX"/> GPU shaders.
/// </summary>
public static class VFXShaders
{
    /// <summary>GPU-resident, premultiplied particle billboards.</summary>
    public static GeneratedShaderModule Sprites => VFXSpriteShader.Module;
    /// <summary>Billboard graphics program for a premultiplied blend pipeline.</summary>
    public static ShaderProgramReference SpritePass => VFXSpriteShader.Pass;

    /// <summary>Generated shader module for camera-facing ribbon and trail strips.</summary>
    public static GeneratedShaderModule Ribbons => VFXRibbonShader.Module;
    /// <summary>Graphics program for premultiplied trail rendering.</summary>
    public static ShaderProgramReference RibbonPass => VFXRibbonShader.Pass;
    /// <summary>Generated scene-lit indexed mesh particle shader module.</summary>
    public static GeneratedShaderModule LitMeshParticles => VFXMeshParticleShader.Module;
    /// <summary>Graphics program for indexed instanced mesh particles.</summary>
    public static ShaderProgramReference LitMeshParticlePass => VFXMeshParticleShader.Pass;
    /// <summary>Generated GPU kernel for automatic screen-space scene-depth collision and bounce.</summary>
    public static GeneratedShaderModule SceneDepthCollision => VFXDepthCollisionShader.Module;
    /// <summary>Compute program consuming the standard particle pool and NormalDepth bindings.</summary>
    public static ShaderProgramReference SceneDepthCollisionPass => VFXDepthCollisionShader.Pass;

    /// <summary>Gets the generated shader module for GPU-resident VFX diagnostics.</summary>
    public static GeneratedShaderModule DiagnosticsBackground => VFXDiagnosticsBackgroundShader.Module;
    /// <summary>Full-screen grid slice and event/spawn budget graphics program.</summary>
    public static ShaderProgramReference DiagnosticsBackgroundPass => VFXDiagnosticsBackgroundShader.Pass;
    /// <summary>Instanced live-particle occupancy overlay graphics program.</summary>
    public static GeneratedShaderModule DiagnosticsParticles => VFXDiagnosticsParticlesShader.Module;
    /// <summary>Live-particle occupancy overlay graphics program.</summary>
    public static ShaderProgramReference DiagnosticsParticlesPass => VFXDiagnosticsParticlesShader.Pass;

    /// <summary>Attractor with XY swirl. Control0 is center and attraction; Control1.xy are swirl and drag.</summary>
    public static VFXKernel VortexKernel => Vortex.Kernel;

    /// <summary>2D/3D ping-pong diffusion and decay kernel. Control0.x is diffusion rate; Control0.y is decay rate.</summary>
    public static VFXGridKernel GridDiffusionKernel => GridDiffusion.Kernel;

    /// <summary>Gets the generated shader module for the GPU particle simulation compute shader.</summary>
    public static GeneratedShaderModule ParticleSim => VFXParticleSimShader.Module;

    /// <summary>Gets the stable typed entry reference for the GPU particle simulation compute shader.</summary>
    public static ShaderEntryReference ParticleSimEntry => VFXParticleSimShader.Entries.VFXParticleSimCS;

    /// <summary>Compute program with the particle simulation resource layout.</summary>
    public static ShaderProgramReference ParticleSimProgram => VFXParticleSimShader.Pass;

    /// <summary>Binds the simulation constants and resident particle pool for the current dispatch.</summary>
    public static void BindParticleSim(IRHICommandList cmd, in GpuParticleSimConstants constants, RHIBufferHandle particles)
    {
        VFXParticleSimShader.Bindings.SetConstants(cmd, in constants);
        VFXParticleSimShader.Bindings.SetParticlesUav(cmd, particles);
    }

    /// <summary>Gets the generated shader module demonstrating grid, texture, depth, and mesh data interfaces.</summary>
    public static GeneratedShaderModule DataInterfaceProbe => VFXDataInterfaceProbeShader.Module;

    /// <summary>Gets the compute entry that samples data interfaces into resident particle slots.</summary>
    public static ShaderEntryReference DataInterfaceProbeEntry => VFXDataInterfaceProbeShader.Entries.SampleCS;

    /// <summary>Gets the typed compute program that samples grid, color/depth, and mesh interfaces.</summary>
    public static ShaderProgramReference DataInterfaceProbeProgram => VFXDataInterfaceProbeShader.Pass;

    /// <summary>Standalone GPU particle event counter and cursor reset compute shader module.</summary>
    public static GeneratedShaderModule EventReset => VFXEventResetShader.Module;
    /// <summary>Compute program for <see cref="EventReset"/>.</summary>
    public static ShaderProgramReference EventResetPass => VFXEventResetShader.Pass;

    /// <summary>Standalone GPU source particle snapshot capture compute shader module.</summary>
    public static GeneratedShaderModule EventCapture => VFXEventCaptureShader.Module;
    /// <summary>Compute program for <see cref="EventCapture"/>.</summary>
    public static ShaderProgramReference EventCapturePass => VFXEventCaptureShader.Pass;

    /// <summary>Standalone GPU birth/death/collision event generation compute shader module.</summary>
    public static GeneratedShaderModule EventGenerate => VFXEventGenerateShader.Module;
    /// <summary>Compute program for <see cref="EventGenerate"/>.</summary>
    public static ShaderProgramReference EventGeneratePass => VFXEventGenerateShader.Pass;

    /// <summary>Standalone GPU child pool free-list collection compute shader module.</summary>
    public static GeneratedShaderModule EventCollectFree => VFXEventCollectFreeShader.Module;
    /// <summary>Compute program for <see cref="EventCollectFree"/>.</summary>
    public static ShaderProgramReference EventCollectFreePass => VFXEventCollectFreeShader.Pass;

    /// <summary>Standalone GPU indirect dispatch argument preparation compute shader module.</summary>
    public static GeneratedShaderModule EventPrepareDispatch => VFXEventPrepareDispatchShader.Module;
    /// <summary>Compute program for <see cref="EventPrepareDispatch"/>.</summary>
    public static ShaderProgramReference EventPrepareDispatchPass => VFXEventPrepareDispatchShader.Pass;

    /// <summary>Standalone GPU indirectly dispatched child spawning compute shader module.</summary>
    public static GeneratedShaderModule EventSpawn => VFXEventSpawnShader.Module;
    /// <summary>Compute program for <see cref="EventSpawn"/>.</summary>
    public static ShaderProgramReference EventSpawnPass => VFXEventSpawnShader.Pass;
}
