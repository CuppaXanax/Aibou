using Aibou.RHI;

namespace Aibou.VFX;

/// <summary>Ordered fixed-slot stages shared by CPU and GPU simulation. Construct once per effect.</summary>
public sealed class VFXKernelStack
{
    private readonly List<Stage> _stages = [];
    private RHIPipelineHandle[]? _pipelines;

    /// <summary>Append a stage. Substeps divide the interval; optional pure controls run once per substep.</summary>
    public VFXKernelStack Then(VFXKernel kernel, int substeps = 1, Func<VFXFrame, int, VFXFrame>? controls = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(substeps);
        if (_pipelines is not null)
        {
            throw new InvalidOperationException("Cannot append stages after binding GPU pipelines.");
        }
        _stages.Add(new Stage(kernel, substeps, controls));
        return this;
    }

    /// <summary>Resolve caller-owned pipelines once, or rebind after a device change.</summary>
    public VFXKernelStack Bind(Func<VFXKernel, RHIPipelineHandle> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var handles = new RHIPipelineHandle[_stages.Count];
        for (int i = 0; i < handles.Length; i++)
        {
            handles[i] = resolve(_stages[i].Kernel);
            if (!handles[i].IsValid)
            {
                throw new InvalidOperationException($"Missing compute pipeline for stage {i}.");
            }
        }
        _pipelines = handles;
        return this;
    }

    /// <summary>Evaluate each stage directly over the same fixed slots.</summary>
    public void Run(Span<VFXParticle> particles, VFXFrame frame)
    {
        frame.Count = (uint)particles.Length;
        foreach (var stage in _stages)
        {
            for (int i = 0; i < stage.Substeps; i++)
            {
                stage.Kernel.Run(particles, stage.Sample(frame, i));
            }
        }
    }

    /// <summary>Record the same sequence over a resident pool, without CPU readback.</summary>
    public void Dispatch(IRHICommandList commands, GpuParticlePool pool, VFXFrame frame)
    {
        var pipelines = _pipelines ?? throw new InvalidOperationException("Bind GPU pipelines before dispatch.");
        frame.Count = pool.Count;
        for (int i = 0; i < _stages.Count; i++)
        {
            var stage = _stages[i];
            for (int step = 0; step < stage.Substeps; step++)
            {
                pool.Dispatch(commands, pipelines[i], stage.Sample(frame, step));
            }
        }
    }

    private sealed record Stage(VFXKernel Kernel, int Substeps, Func<VFXFrame, int, VFXFrame>? Controls)
    {
        internal VFXFrame Sample(VFXFrame frame, int step)
        {
            frame.DeltaTime /= Substeps;
            frame.Time += step * frame.DeltaTime;
            return Controls is null ? frame : Controls(frame, step);
        }
    }
}
