using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Ordered ping-pong grid stages shared by CPU and GPU simulation. Construct once per effect.</summary>
public sealed class VfxGridKernelStack
{
    private readonly List<Stage> _stages = [];
    private RhiPipelineHandle[]? _pipelines;

    /// <summary>Append a stage. Substeps divide the interval; optional pure controls run once per substep.</summary>
    public VfxGridKernelStack Then(VfxGridKernel kernel, int substeps = 1, Func<VfxGridFrame, int, VfxGridFrame>? controls = null)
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
    public VfxGridKernelStack Bind(Func<VfxGridKernel, RhiPipelineHandle> resolve)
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

    /// <summary>Evaluate each stage and substep on the CPU over a double-buffered <see cref="VfxGrid"/>.</summary>
    public void Run(VfxGrid grid, VfxGridFrame frame)
    {
        ArgumentNullException.ThrowIfNull(grid);
        frame.Width = (uint)grid.Width;
        frame.Height = (uint)grid.Height;
        frame.Depth = (uint)grid.Depth;
        foreach (var stage in _stages)
        {
            for (int step = 0; step < stage.Substeps; step++)
            {
                grid.Step(stage.Kernel, stage.Sample(frame, step));
            }
        }
    }

    /// <summary>Record the same sequence over a resident <see cref="GpuVfxGrid"/>, without CPU readback.</summary>
    public void Dispatch(IRhiCommandList commands, GpuVfxGrid grid, VfxGridFrame frame)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(grid);
        var pipelines = _pipelines ?? throw new InvalidOperationException("Bind GPU pipelines before dispatch.");
        frame.Width = (uint)grid.Width;
        frame.Height = (uint)grid.Height;
        frame.Depth = (uint)grid.Depth;
        for (int i = 0; i < _stages.Count; i++)
        {
            var stage = _stages[i];
            for (int step = 0; step < stage.Substeps; step++)
            {
                grid.Dispatch(commands, pipelines[i], stage.Sample(frame, step));
            }
        }
    }

    private sealed record Stage(VfxGridKernel Kernel, int Substeps, Func<VfxGridFrame, int, VfxGridFrame>? Controls)
    {
        internal VfxGridFrame Sample(VfxGridFrame frame, int step)
        {
            frame.DeltaTime /= Substeps;
            frame.Time += step * frame.DeltaTime;
            return Controls is null ? frame : Controls(frame, step);
        }
    }
}
