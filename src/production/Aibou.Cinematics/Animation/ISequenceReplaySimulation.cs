namespace Aibou.Cinematics.Animation;

/// <summary>Adapter for deterministic fixed-step state that can be captured and restored without reflection.</summary>
/// <typeparam name="TState">Value-type checkpoint owned by the host simulation.</typeparam>
public interface ISequenceReplaySimulation<TState>
    where TState : struct
{
    /// <summary>Captures the current deterministic state.</summary>
    TState Capture();

    /// <summary>Restores a previously captured state.</summary>
    void Restore(TState state);

    /// <summary>
    /// Executes one deterministic fixed step. Normal sequence playback supplies one-based indices; preroll may
    /// supply negative indices through zero.
    /// </summary>
    void Step(long stepIndex);
}
