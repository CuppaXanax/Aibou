using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>
/// Exposes the generated shader modules for built-in <see cref="Aibou.Vfx"/> GPU shaders.
/// </summary>
public static class VfxShaders
{
    /// <summary>GPU-resident, premultiplied particle billboards.</summary>
    public static GeneratedShaderModule Sprites => VfxSpriteShader.Module;
    /// <summary>Billboard graphics program for a premultiplied blend pipeline.</summary>
    public static ShaderProgramReference SpritePass => VfxSpriteShader.Pass;

    /// <summary>Generated shader module for camera-facing ribbon and trail strips.</summary>
    public static GeneratedShaderModule Ribbons => VfxRibbonShader.Module;
    /// <summary>Graphics program for premultiplied trail rendering.</summary>
    public static ShaderProgramReference RibbonPass => VfxRibbonShader.Pass;
    /// <summary>Generated scene-lit indexed mesh particle shader module.</summary>
    public static GeneratedShaderModule LitMeshParticles => VfxMeshParticleShader.Module;
    /// <summary>Graphics program for indexed instanced mesh particles.</summary>
    public static ShaderProgramReference LitMeshParticlePass => VfxMeshParticleShader.Pass;
    /// <summary>Generated GPU kernel for automatic screen-space scene-depth collision and bounce.</summary>
    public static GeneratedShaderModule SceneDepthCollision => VfxDepthCollisionShader.Module;
    /// <summary>Compute program consuming the standard particle pool and NormalDepth bindings.</summary>
    public static ShaderProgramReference SceneDepthCollisionPass => VfxDepthCollisionShader.Pass;

    /// <summary>Gets the generated shader module for GPU-resident VFX diagnostics.</summary>
    public static GeneratedShaderModule DiagnosticsBackground => VfxDiagnosticsBackgroundShader.Module;
    /// <summary>Full-screen grid slice and event/spawn budget graphics program.</summary>
    public static ShaderProgramReference DiagnosticsBackgroundPass => VfxDiagnosticsBackgroundShader.Pass;
    /// <summary>Instanced live-particle occupancy overlay graphics program.</summary>
    public static GeneratedShaderModule DiagnosticsParticles => VfxDiagnosticsParticlesShader.Module;
    /// <summary>Live-particle occupancy overlay graphics program.</summary>
    public static ShaderProgramReference DiagnosticsParticlesPass => VfxDiagnosticsParticlesShader.Pass;

    /// <summary>Attractor with XY swirl. Control0 is center and attraction; Control1.xy are swirl and drag.</summary>
    public static VfxKernel VortexKernel => Vortex.Kernel;

    /// <summary>2D/3D ping-pong diffusion and decay kernel. Control0.x is diffusion rate; Control0.y is decay rate.</summary>
    public static VfxGridKernel GridDiffusionKernel => GridDiffusion.Kernel;

    /// <summary>Gets the generated shader module for the GPU particle simulation compute shader.</summary>
    public static GeneratedShaderModule ParticleSim => VfxParticleSimShader.Module;

    /// <summary>Gets the stable typed entry reference for the GPU particle simulation compute shader.</summary>
    public static ShaderEntryReference ParticleSimEntry => VfxParticleSimShader.Entries.VfxParticleSimCS;

    /// <summary>Compute program with the particle simulation resource layout.</summary>
    public static ShaderProgramReference ParticleSimProgram => VfxParticleSimShader.Pass;

    /// <summary>Binds the simulation constants and resident particle pool for the current dispatch.</summary>
    public static void BindParticleSim(IRhiCommandList cmd, in GpuParticleSimConstants constants, RhiBufferHandle particles)
    {
        VfxParticleSimShader.Bindings.SetConstants(cmd, in constants);
        VfxParticleSimShader.Bindings.SetParticlesUav(cmd, particles);
    }

    /// <summary>Gets the generated shader module demonstrating grid, texture, depth, and mesh data interfaces.</summary>
    public static GeneratedShaderModule DataInterfaceProbe => VfxDataInterfaceProbeShader.Module;

    /// <summary>Gets the compute entry that samples data interfaces into resident particle slots.</summary>
    public static ShaderEntryReference DataInterfaceProbeEntry => VfxDataInterfaceProbeShader.Entries.SampleCS;

    /// <summary>Gets the typed compute program that samples grid, color/depth, and mesh interfaces.</summary>
    public static ShaderProgramReference DataInterfaceProbeProgram => VfxDataInterfaceProbeShader.Pass;

    /// <summary>Standalone GPU particle event counter and cursor reset compute shader module.</summary>
    public static GeneratedShaderModule EventReset => VfxEventResetShader.Module;
    /// <summary>Compute program for <see cref="EventReset"/>.</summary>
    public static ShaderProgramReference EventResetPass => VfxEventResetShader.Pass;

    /// <summary>Standalone GPU source particle snapshot capture compute shader module.</summary>
    public static GeneratedShaderModule EventCapture => VfxEventCaptureShader.Module;
    /// <summary>Compute program for <see cref="EventCapture"/>.</summary>
    public static ShaderProgramReference EventCapturePass => VfxEventCaptureShader.Pass;

    /// <summary>Standalone GPU birth/death/collision event generation compute shader module.</summary>
    public static GeneratedShaderModule EventGenerate => VfxEventGenerateShader.Module;
    /// <summary>Compute program for <see cref="EventGenerate"/>.</summary>
    public static ShaderProgramReference EventGeneratePass => VfxEventGenerateShader.Pass;

    /// <summary>Standalone GPU child pool free-list collection compute shader module.</summary>
    public static GeneratedShaderModule EventCollectFree => VfxEventCollectFreeShader.Module;
    /// <summary>Compute program for <see cref="EventCollectFree"/>.</summary>
    public static ShaderProgramReference EventCollectFreePass => VfxEventCollectFreeShader.Pass;

    /// <summary>Standalone GPU indirect dispatch argument preparation compute shader module.</summary>
    public static GeneratedShaderModule EventPrepareDispatch => VfxEventPrepareDispatchShader.Module;
    /// <summary>Compute program for <see cref="EventPrepareDispatch"/>.</summary>
    public static ShaderProgramReference EventPrepareDispatchPass => VfxEventPrepareDispatchShader.Pass;

    /// <summary>Standalone GPU indirectly dispatched child spawning compute shader module.</summary>
    public static GeneratedShaderModule EventSpawn => VfxEventSpawnShader.Module;
    /// <summary>Compute program for <see cref="EventSpawn"/>.</summary>
    public static ShaderProgramReference EventSpawnPass => VfxEventSpawnShader.Pass;
}
