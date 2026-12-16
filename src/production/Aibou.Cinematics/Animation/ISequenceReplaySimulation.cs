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

    /// <summary>Executes exactly one step with the supplied one-based fixed-step index.</summary>
    void Step(long stepIndex);
}
