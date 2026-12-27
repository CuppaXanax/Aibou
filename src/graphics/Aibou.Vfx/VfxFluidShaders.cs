using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>
/// Exposes the generated <see cref="AibouShaderAttribute"/> compute, slice display, and volume shader modules
/// used by <see cref="GpuVfxFluid"/>.
/// </summary>
public static class VfxFluidShaders
{
    /// <summary>Compute shader module injecting Gaussian emitter/impulse splats into a fluid grid.</summary>
    public static GeneratedShaderModule Splat => VfxFluidSplatShader.Module;
    /// <summary>Compute program reference for <see cref="Splat"/>.</summary>
    public static ShaderProgramReference SplatPass => VfxFluidSplatShader.Pass;

    /// <summary>Compute shader module advecting velocity with buoyancy, vorticity confinement, and wind.</summary>
    public static GeneratedShaderModule AdvectVelocity => VfxFluidAdvectVelocityShader.Module;
    /// <summary>Compute program reference for <see cref="AdvectVelocity"/>.</summary>
    public static ShaderProgramReference AdvectVelocityPass => VfxFluidAdvectVelocityShader.Pass;

    /// <summary>Compute shader module computing velocity divergence and warm-starting pressure.</summary>
    public static GeneratedShaderModule Divergence => VfxFluidDivergenceShader.Module;
    /// <summary>Compute program reference for <see cref="Divergence"/>.</summary>
    public static ShaderProgramReference DivergencePass => VfxFluidDivergenceShader.Pass;

    /// <summary>Compute shader module running one Jacobi pressure Poisson iteration.</summary>
    public static GeneratedShaderModule PressureJacobi => VfxFluidPressureJacobiShader.Module;
    /// <summary>Compute program reference for <see cref="PressureJacobi"/>.</summary>
    public static ShaderProgramReference PressureJacobiPass => VfxFluidPressureJacobiShader.Pass;

    /// <summary>Compute shader module projecting velocity onto a divergence-free field.</summary>
    public static GeneratedShaderModule Project => VfxFluidProjectShader.Module;
    /// <summary>Compute program reference for <see cref="Project"/>.</summary>
    public static ShaderProgramReference ProjectPass => VfxFluidProjectShader.Pass;

    /// <summary>Compute shader module advecting smoke, ink, or combusting fire fields.</summary>
    public static GeneratedShaderModule AdvectField => VfxFluidAdvectFieldShader.Module;
    /// <summary>Compute program reference for <see cref="AdvectField"/>.</summary>
    public static ShaderProgramReference AdvectFieldPass => VfxFluidAdvectFieldShader.Pass;

    /// <summary>Compute shader module stepping a 2D damped shallow-water ripple heightfield.</summary>
    public static GeneratedShaderModule RippleStep => VfxFluidRippleStepShader.Module;
    /// <summary>Compute program reference for <see cref="RippleStep"/>.</summary>
    public static ShaderProgramReference RippleStepPass => VfxFluidRippleStepShader.Pass;

    /// <summary>Fullscreen-triangle graphics shader module visualizing any fluid grid slice.</summary>
    public static GeneratedShaderModule Display => VfxFluidDisplayShader.Module;
    /// <summary>Graphics program reference for <see cref="Display"/>.</summary>
    public static ShaderProgramReference DisplayPass => VfxFluidDisplayShader.Pass;

    /// <summary>Fullscreen-triangle graphics shader module raymarching a 3D world-space fluid volume.</summary>
    public static GeneratedShaderModule Volume => VfxFluidVolumeShader.Module;
    /// <summary>Graphics program reference for <see cref="Volume"/>.</summary>
    public static ShaderProgramReference VolumePass => VfxFluidVolumeShader.Pass;
}
