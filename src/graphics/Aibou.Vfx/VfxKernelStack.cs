using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Ordered fixed-slot stages shared by CPU and GPU simulation. Construct once per effect.</summary>
public sealed class VfxKernelStack
{
    private readonly List<Stage> _stages = [];
    private RhiPipelineHandle[]? _pipelines;

    /// <summary>Append a stage. Substeps divide the interval; optional pure controls run once per substep.</summary>
    public VfxKernelStack Then(VfxKernel kernel, int substeps = 1, Func<VfxFrame, int, VfxFrame>? controls = null)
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
    public VfxKernelStack Bind(Func<VfxKernel, RhiPipelineHandle> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var handles = new RhiPipelineHandle[_stages.Count];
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
    public void Run(Span<VfxParticle> particles, VfxFrame frame)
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
    public void Dispatch(IRhiCommandList commands, GpuParticlePool pool, VfxFrame frame)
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

    private sealed record Stage(VfxKernel Kernel, int Substeps, Func<VfxFrame, int, VfxFrame>? Controls)
    {
        internal VfxFrame Sample(VfxFrame frame, int step)
        {
            frame.DeltaTime /= Substeps;
            frame.Time += step * frame.DeltaTime;
            return Controls is null ? frame : Controls(frame, step);
        }
    }
}
