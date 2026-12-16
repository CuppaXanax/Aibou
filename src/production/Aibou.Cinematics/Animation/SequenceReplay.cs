using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Replays deterministic fixed steps from the nearest compatible checkpoint for arbitrary sequence ticks.</summary>
/// <typeparam name="TState">Value-type checkpoint supplied by the host simulation.</typeparam>
public sealed class SequenceReplay<TState>
    where TState : struct
{
    private readonly SequencePlan _plan;
    private readonly ISequenceReplaySimulation<TState> _simulation;
    private readonly FrameRate _fixedRate;
    private readonly Checkpoint[] _checkpoints;
    private readonly int _checkpointInterval;
    private int _checkpointCount;

    /// <summary>Creates a replay runner and captures its immutable initial checkpoint.</summary>
    public SequenceReplay(SequencePlan plan, ISequenceReplaySimulation<TState> simulation, FrameRate fixedRate,
        int checkpointCapacity = 128, int checkpointInterval = 60)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(simulation);
        if (fixedRate.Numerator == 0)
        {
            throw new ArgumentException("Fixed-step rate must be initialized.", nameof(fixedRate));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(checkpointCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(checkpointInterval);
        _plan = plan;
        _simulation = simulation;
        _fixedRate = fixedRate;
        _checkpoints = new Checkpoint[checkpointCapacity];
        _checkpointInterval = checkpointInterval;
        _checkpoints[0] = new(0, simulation.Capture());
        _checkpointCount = 1;
    }

    /// <summary>Gets the number of retained checkpoints, including the initial state.</summary>
    public int CheckpointCount => _checkpointCount;

    /// <summary>Restores the nearest checkpoint and advances fixed steps to the requested sequence boundary.</summary>
    public void ReplayTo(long sequenceTick)
    {
        if (sequenceTick < 0 || sequenceTick > _plan.DurationTicks)
        {
            throw new ArgumentOutOfRangeException(nameof(sequenceTick));
        }

        long targetStep = _plan.Rate.ConvertFloor(sequenceTick, _fixedRate);
        int checkpointIndex = 0;
        for (int i = 1; i < _checkpointCount && _checkpoints[i].Step <= targetStep; i++)
        {
            checkpointIndex = i;
        }

        Checkpoint checkpoint = _checkpoints[checkpointIndex];
        _simulation.Restore(checkpoint.State);
        long step = checkpoint.Step;
        while (step < targetStep)
        {
            step++;
            _simulation.Step(step);
            if (step % _checkpointInterval == 0 && _checkpointCount < _checkpoints.Length)
            {
                _checkpoints[_checkpointCount++] = new(step, _simulation.Capture());
            }
        }
    }

    /// <summary>Restores the initial checkpoint and discards all later checkpoints.</summary>
    public void Reset()
    {
        _simulation.Restore(_checkpoints[0].State);
        _checkpointCount = 1;
    }

    private readonly record struct Checkpoint(long Step, TState State);
}
