using Aibou.Cinematics.Animation;

namespace Aibou.Samples.Cinematics;

internal sealed class ReplaySampleSimulation :
    ISequenceReplaySimulation<ReplaySampleSimulation.State>,
    ISequenceReplayLifetime
{
    private bool _isSpawned;
    private State _state;

    public int SpawnCount { get; private set; }
    public int DespawnCount { get; private set; }

    public void Spawn()
    {
        if (_isSpawned)
        {
            throw new InvalidOperationException("The replay sample instance is already spawned.");
        }

        _isSpawned = true;
        _state = default;
        SpawnCount++;
    }

    public State Capture()
    {
        EnsureSpawned();
        return _state;
    }

    public void Restore(State state)
    {
        EnsureSpawned();
        _state = state;
    }

    public void Step(long stepIndex)
    {
        EnsureSpawned();
        _state = new(stepIndex, _state.PreviewX + 1f / 60f);
    }

    public void Despawn()
    {
        if (!_isSpawned)
        {
            throw new InvalidOperationException("The replay sample instance is not spawned.");
        }

        _isSpawned = false;
        DespawnCount++;
    }

    private void EnsureSpawned()
    {
        if (!_isSpawned)
        {
            throw new InvalidOperationException("Spawn the sample replay instance before using it.");
        }
    }

    internal readonly record struct State(long StepIndex, float PreviewX);
}
