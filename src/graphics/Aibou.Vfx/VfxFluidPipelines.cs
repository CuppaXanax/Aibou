using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>
/// Compute and optional display/volume pipeline handles required to step and draw a
/// <see cref="GpuVfxFluid"/>. Compile once per device from <see cref="VfxFluidShaders"/>; the
/// caller or a configured <see cref="GpuVfxEffect"/> owns their lifetime.
/// </summary>
public readonly struct VfxFluidPipelines
{
    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.Splat"/>.</summary>
    public RhiPipelineHandle Splat { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.AdvectVelocity"/>.</summary>
    public RhiPipelineHandle AdvectVelocity { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.Divergence"/>.</summary>
    public RhiPipelineHandle Divergence { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.PressureJacobi"/>.</summary>
    public RhiPipelineHandle PressureJacobi { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.Project"/>.</summary>
    public RhiPipelineHandle Project { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.AdvectField"/>.</summary>
    public RhiPipelineHandle AdvectField { get; init; }

    /// <summary>Compute pipeline compiled from <see cref="VfxFluidShaders.RippleStep"/>.</summary>
    public RhiPipelineHandle RippleStep { get; init; }

    /// <summary>Optional graphics pipeline compiled from <see cref="VfxFluidShaders.Display"/>.</summary>
    public RhiPipelineHandle Display { get; init; }

    /// <summary>Optional graphics pipeline compiled from <see cref="VfxFluidShaders.Volume"/> for 3D volume raymarching.</summary>
    public RhiPipelineHandle Volume { get; init; }

    internal void ValidateFor(VfxFluidKind kind, int pressureIterations)
    {
        if (!Splat.IsValid)
        {
            throw new InvalidOperationException("VfxFluidPipelines.Splat must be a valid compute pipeline.");
        }

        if (kind == VfxFluidKind.Ripples)
        {
            if (!RippleStep.IsValid)
            {
                throw new InvalidOperationException("VfxFluidPipelines.RippleStep must be a valid compute pipeline for Ripples.");
            }
            return;
        }

        if (!AdvectVelocity.IsValid || !AdvectField.IsValid)
        {
            throw new InvalidOperationException("VfxFluidPipelines.AdvectVelocity and AdvectField must be valid compute pipelines.");
        }

        if (pressureIterations > 0 && (!Divergence.IsValid || !PressureJacobi.IsValid || !Project.IsValid))
        {
            throw new InvalidOperationException(
                "VfxFluidPipelines.Divergence, PressureJacobi, and Project must be valid compute pipelines when PressureIterations > 0.");
        }
    }
}
