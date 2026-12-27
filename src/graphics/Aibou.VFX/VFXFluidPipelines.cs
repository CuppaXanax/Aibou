using Aibou.RHI;

namespace Aibou.VFX;

/// <summary>
/// Compute and optional display/volume pipeline handles required to step and draw a
/// <see cref="GpuVFXFluid"/>. Compile once per device from <see cref="VFXFluidShaders"/>; the
/// caller or a configured <see cref="GpuVFXEffect"/> owns their lifetime.
/// </summary>
public readonly struct VFXFluidPipelines
{
    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.Splat"/>.</summary>
    public RHIPipelineHandle Splat { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.AdvectVelocity"/>.</summary>
    public RHIPipelineHandle AdvectVelocity { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.Divergence"/>.</summary>
    public RHIPipelineHandle Divergence { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.PressureJacobi"/>.</summary>
    public RHIPipelineHandle PressureJacobi { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.Project"/>.</summary>
    public RHIPipelineHandle Project { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.AdvectField"/>.</summary>
    public RHIPipelineHandle AdvectField { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VFXFluidShaders.RippleStep"/>.</summary>
    public RHIPipelineHandle RippleStep { get; init; }

    /// <summary>Optional graphics pipeline compiled from <see cref="VFXFluidShaders.Display"/>.</summary>
    public RHIPipelineHandle Display { get; init; }

    /// <summary>Optional graphics pipeline compiled from <see cref="VFXFluidShaders.Volume"/> for 3D volume raymarching.</summary>
    public RHIPipelineHandle Volume { get; init; }

    internal void ValidateFor(VFXFluidKind kind, int pressureIterations)
    {
        if (!Splat.IsValid)
        {
            throw new InvalidOperationException("VFXFluidPipelines.Splat must be a valid compute pipeline.");
        }

        if (kind == VFXFluidKind.Ripples)
        {
            if (!RippleStep.IsValid)
            {
                throw new InvalidOperationException("VFXFluidPipelines.RippleStep must be a valid compute pipeline for Ripples.");
            }
            return;
        }

        if (!AdvectVelocity.IsValid || !AdvectField.IsValid)
        {
            throw new InvalidOperationException("VFXFluidPipelines.AdvectVelocity and AdvectField must be valid compute pipelines.");
        }

        if (pressureIterations > 0 && (!Divergence.IsValid || !PressureJacobi.IsValid || !Project.IsValid))
        {
            throw new InvalidOperationException(
                "VFXFluidPipelines.Divergence, PressureJacobi, and Project must be valid compute pipelines when PressureIterations > 0.");
        }
    }
}
