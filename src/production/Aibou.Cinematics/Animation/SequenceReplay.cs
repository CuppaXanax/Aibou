using Aibou.Core.Time;

namespace Aibou.Cinematics.Animation;

/// <summary>Reconstructs state by restoring the nearest fixed-step checkpoint and replaying deterministic inputs.</summary>
/// <typeparam name="TState">Value-type checkpoint supplied by the host simulation.</typeparam>
public sealed class SequenceReplay<TState> : IDisposable
    where TState : struct
{
    private readonly SequencePlan _plan;
    private readonly ISequenceReplaySimulation<TState> _simulation;
    private readonly ISequenceReplayLifetime? _lifetime;
    private readonly FrameRate _fixedRate;
    private readonly Checkpoint[] _checkpoints;
    private readonly int _checkpointInterval;
    private readonly int _preRollSteps;
    private TState _spawnState;
    private int _checkpointCount;
    private long _currentStep;
    private bool _hasSpawnState;
    private bool _isValid;
    private bool _disposed;

    /// <summary>Creates a borrowed replay runner and captures its initial checkpoint.</summary>
    public SequenceReplay(SequencePlan plan, ISequenceReplaySimulation<TState> simulation, FrameRate fixedRate,
        int checkpointCapacity = 128, int checkpointInterval = 60)
        : this(plan, simulation, fixedRate, checkpointCapacity, checkpointInterval, 0, null)
    {
    }

    /// <summary>
    /// Creates an owned replay session. It spawns once, simulates preroll, and despawns on disposal.
    /// Checkpoint state must include every deterministic child lifetime the adapter reconstructs.
    /// </summary>
    public SequenceReplay(SequencePlan plan, ISequenceReplaySimulation<TState> simulation, FrameRate fixedRate,
        ISequenceReplayLifetime lifetime, int checkpointCapacity = 128, int checkpointInterval = 60,
        int preRollSteps = 0)
        : this(plan, simulation, fixedRate, checkpointCapacity, checkpointInterval, preRollSteps,
            lifetime ?? throw new ArgumentNullException(nameof(lifetime)))
    {
    }

    private SequenceReplay(SequencePlan plan, ISequenceReplaySimulation<TState> simulation, FrameRate fixedRate,
        int checkpointCapacity, int checkpointInterval, int preRollSteps, ISequenceReplayLifetime? lifetime)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(simulation);
        if (fixedRate.Numerator == 0)
        {
            throw new ArgumentException("Fixed-step rate must be initialized.", nameof(fixedRate));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(checkpointCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(checkpointInterval);
        ArgumentOutOfRangeException.ThrowIfNegative(preRollSteps);
        _plan = plan;
        _simulation = simulation;
        _lifetime = lifetime;
        _fixedRate = fixedRate;
        _checkpoints = new Checkpoint[checkpointCapacity];
        _checkpointInterval = checkpointInterval;
        _preRollSteps = preRollSteps;

        bool spawnAttempted = false;
        try
        {
            if (lifetime is not null)
            {
                spawnAttempted = true;
                lifetime.Spawn();
            }

            _spawnState = simulation.Capture();
            _hasSpawnState = true;
            if (_preRollSteps == 0)
            {
                _checkpoints[0] = new(0, _spawnState);
            }
            else
            {
                RunPreroll();
                _checkpoints[0] = new(0, simulation.Capture());
            }

            _checkpointCount = 1;
            _currentStep = 0;
            _isValid = true;
        }
        catch
        {
            if (spawnAttempted)
            {
                try
                {
                    if (_hasSpawnState)
                    {
                        simulation.Restore(_spawnState);
                    }
                }
                finally
                {
                    lifetime!.Despawn();
                }
            }

            throw;
        }
    }

    /// <summary>Gets the number of retained checkpoints, including the post-preroll initial state.</summary>
    public int CheckpointCount => _checkpointCount;

    /// <summary>Gets the fixed-step index represented by the current simulation state.</summary>
    public long CurrentStep => _currentStep;

    /// <summary>Restores the nearest checkpoint and advances fixed steps to the requested sequence boundary.</summary>
    public void ReplayTo(long sequenceTick)
    {
        ThrowIfUnavailable();
        if (sequenceTick < 0 || sequenceTick > _plan.DurationTicks)
        {
            throw new ArgumentOutOfRangeException(nameof(sequenceTick));
        }

        long targetStep = _plan.Rate.ConvertFloor(sequenceTick, _fixedRate);
        if (targetStep == _currentStep)
        {
            return;
        }

        int checkpointIndex = 0;
        for (int i = 1; i < _checkpointCount && _checkpoints[i].Step <= targetStep; i++)
        {
            checkpointIndex = i;
        }

        Checkpoint checkpoint = _checkpoints[checkpointIndex];
        _simulation.Restore(checkpoint.State);
        _currentStep = checkpoint.Step;
        long step = checkpoint.Step;
        while (step < targetStep)
        {
            step++;
            _simulation.Step(step);
            _currentStep = step;
            if (step % _checkpointInterval == 0)
            {
                StoreCheckpoint(step);
            }
        }
    }

    /// <summary>Restores the spawned state, reruns preroll, and discards all later checkpoints.</summary>
    public void Reset()
    {
        ThrowIfUnavailable();
        _isValid = false;
        _checkpointCount = 0;
        _simulation.Restore(_spawnState);
        if (_preRollSteps == 0)
        {
            _checkpoints[0] = new(0, _spawnState);
        }
        else
        {
            RunPreroll();
            _checkpoints[0] = new(0, _simulation.Capture());
        }

        _checkpointCount = 1;
        _currentStep = 0;
        _isValid = true;
    }

    /// <summary>Restores the pre-preroll state and releases an owned preview instance, if present.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_lifetime is null || !_hasSpawnState)
        {
            return;
        }

        try
        {
            _simulation.Restore(_spawnState);
        }
        finally
        {
            _lifetime.Despawn();
        }
    }

    private void StoreCheckpoint(long step)
    {
        int index = FindCheckpoint(step);
        if (index < _checkpointCount && _checkpoints[index].Step == step)
        {
            _checkpoints[index] = new(step, _simulation.Capture());
            return;
        }

        if (_checkpointCount == _checkpoints.Length)
        {
            if (_checkpointCount <= 1 || step <= _checkpoints[1].Step)
            {
                return;
            }

            Array.Copy(_checkpoints, 2, _checkpoints, 1, _checkpointCount - 2);
            _checkpointCount--;
            index = FindCheckpoint(step);
        }

        Array.Copy(_checkpoints, index, _checkpoints, index + 1, _checkpointCount - index);
        _checkpoints[index] = new(step, _simulation.Capture());
        _checkpointCount++;
    }

    private int FindCheckpoint(long step)
    {
        int low = 1;
        int high = _checkpointCount;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_checkpoints[middle].Step < step)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private void RunPreroll()
    {
        long firstStep = 1L - _preRollSteps;
        for (long step = firstStep; step <= 0; step++)
        {
            _simulation.Step(step);
        }
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isValid || _checkpointCount == 0)
        {
            throw new InvalidOperationException("Replay history is unavailable; reset or create a new replay session.");
        }
    }

    private readonly record struct Checkpoint(long Step, TState State);
}
