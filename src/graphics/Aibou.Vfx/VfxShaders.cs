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

    /// <summary>Gets the generated shader module demonstrating grid, texture, depth, and mesh data interfaces.</summary>
    public static GeneratedShaderModule DataInterfaceProbe => VfxDataInterfaceProbeShader.Module;

    /// <summary>Gets the compute entry that samples data interfaces into resident particle slots.</summary>
    public static ShaderEntryReference DataInterfaceProbeEntry => VfxDataInterfaceProbeShader.Entries.SampleCS;

    /// <summary>Gets the typed compute program that samples grid, color/depth, and mesh interfaces.</summary>
    public static ShaderProgramReference DataInterfaceProbeProgram => VfxDataInterfaceProbeShader.Pass;
}
