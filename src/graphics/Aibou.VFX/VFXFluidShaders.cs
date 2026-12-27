using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>
/// Exposes the generated <see cref="AibouShaderAttribute"/> compute, slice display, and volume shader modules
/// used by <see cref="GpuVFXFluid"/>.
/// </summary>
public static class VFXFluidShaders
{
    /// <summary>Compute shader module injecting Gaussian emitter/impulse splats into a fluid grid.</summary>
    public static GeneratedShaderModule Splat => VFXFluidSplatShader.Module;
    /// <summary>Compute program reference for <see cref="Splat"/>.</summary>
    public static ShaderProgramReference SplatPass => VFXFluidSplatShader.Pass;

    /// <summary>Compute shader module advecting velocity with buoyancy, vorticity confinement, and wind.</summary>
    public static GeneratedShaderModule AdvectVelocity => VFXFluidAdvectVelocityShader.Module;
    /// <summary>Compute program reference for <see cref="AdvectVelocity"/>.</summary>
    public static ShaderProgramReference AdvectVelocityPass => VFXFluidAdvectVelocityShader.Pass;

    /// <summary>Compute shader module computing velocity divergence and warm-starting pressure.</summary>
    public static GeneratedShaderModule Divergence => VFXFluidDivergenceShader.Module;
    /// <summary>Compute program reference for <see cref="Divergence"/>.</summary>
    public static ShaderProgramReference DivergencePass => VFXFluidDivergenceShader.Pass;

    /// <summary>Compute shader module running one Jacobi pressure Poisson iteration.</summary>
    public static GeneratedShaderModule PressureJacobi => VFXFluidPressureJacobiShader.Module;
    /// <summary>Compute program reference for <see cref="PressureJacobi"/>.</summary>
    public static ShaderProgramReference PressureJacobiPass => VFXFluidPressureJacobiShader.Pass;

    /// <summary>Compute shader module projecting velocity onto a divergence-free field.</summary>
    public static GeneratedShaderModule Project => VFXFluidProjectShader.Module;
    /// <summary>Compute program reference for <see cref="Project"/>.</summary>
    public static ShaderProgramReference ProjectPass => VFXFluidProjectShader.Pass;

    /// <summary>Compute shader module advecting smoke, ink, or combusting fire fields.</summary>
    public static GeneratedShaderModule AdvectField => VFXFluidAdvectFieldShader.Module;
    /// <summary>Compute program reference for <see cref="AdvectField"/>.</summary>
    public static ShaderProgramReference AdvectFieldPass => VFXFluidAdvectFieldShader.Pass;

    /// <summary>Compute shader module stepping a 2D damped shallow-water ripple heightfield.</summary>
    public static GeneratedShaderModule RippleStep => VFXFluidRippleStepShader.Module;
    /// <summary>Compute program reference for <see cref="RippleStep"/>.</summary>
    public static ShaderProgramReference RippleStepPass => VFXFluidRippleStepShader.Pass;

    /// <summary>Fullscreen-triangle graphics shader module visualizing any fluid grid slice.</summary>
    public static GeneratedShaderModule Display => VFXFluidDisplayShader.Module;
    /// <summary>Graphics program reference for <see cref="Display"/>.</summary>
    public static ShaderProgramReference DisplayPass => VFXFluidDisplayShader.Pass;

    /// <summary>Fullscreen-triangle graphics shader module raymarching a 3D world-space fluid volume.</summary>
    public static GeneratedShaderModule Volume => VFXFluidVolumeShader.Module;
    /// <summary>Graphics program reference for <see cref="Volume"/>.</summary>
    public static ShaderProgramReference VolumePass => VFXFluidVolumeShader.Pass;
}
