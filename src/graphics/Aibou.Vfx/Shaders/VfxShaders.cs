using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Exposes the generated shader module and compiled backend sources for built-in <see cref="Aibou.Vfx"/> GPU shaders.
/// </summary>
public static class VfxShaders
{
    /// <summary>Gets the generated shader module metadata for the GPU particle simulation compute shader.</summary>
    public static GeneratedShaderModule ParticleSimModule => VfxParticleSimShader.Module;

    /// <summary>Gets the generated HLSL source for the GPU particle simulation compute shader.</summary>
    public static string ParticleSimHlsl => VfxParticleSimShader.Hlsl;

    /// <summary>Gets the generated WGSL source for the GPU particle simulation compute shader.</summary>
    public static string ParticleSimWgsl => VfxParticleSimShader.Wgsl;
}
