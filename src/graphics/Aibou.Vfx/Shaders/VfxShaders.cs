using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Exposes the generated shader modules for built-in <see cref="Aibou.Vfx"/> GPU shaders.
/// </summary>
public static class VfxShaders
{
    /// <summary>Gets the generated shader module for the GPU particle simulation compute shader.</summary>
    public static GeneratedShaderModule ParticleSim => VfxParticleSimShader.Module;
}
