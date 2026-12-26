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

    /// <summary>Attractor with XY swirl. Control0 is center and attraction; Control1.xy are swirl and drag.</summary>
    public static VfxKernel VortexKernel => Vortex.Kernel;

    /// <summary>Gets the generated shader module for the GPU particle simulation compute shader.</summary>
    public static GeneratedShaderModule ParticleSim => VfxParticleSimShader.Module;

    /// <summary>Gets the stable typed entry reference for the GPU particle simulation compute shader.</summary>
    public static ShaderEntryReference ParticleSimEntry => VfxParticleSimShader.Entries.VfxParticleSimCS;
}
