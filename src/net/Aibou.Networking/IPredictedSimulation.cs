using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Defines a deterministic, allocation-free simulation step, quantization, and tolerance comparison contract for <see cref="PredictionController{TInput, TState}"/>.
/// </summary>
/// <typeparam name="TInput">The unmanaged player input command type.</typeparam>
/// <typeparam name="TState">The unmanaged predicted state type.</typeparam>
public interface IPredictedSimulation<TInput, TState>
    where TInput : unmanaged
    where TState : unmanaged
{
    /// <summary>
    /// Advances <paramref name="currentState"/> by one fixed simulation step using <paramref name="input"/> and <paramref name="fixedDeltaTime"/>.
    /// </summary>
    void Step(in TState currentState, in TInput input, float fixedDeltaTime, out TState nextState);

    /// <summary>
    /// Applies the same wire quantization used by the server so client prediction and server snapshots compare identically.
    /// </summary>
    void QuantizeState(in TState state, out TState quantized);

    /// <summary>
    /// Compares <paramref name="predicted"/> against <paramref name="authoritative"/> and outputs any visual position/rotation error delta.
    /// </summary>
    /// <returns><see langword="true"/> if the states match within tolerance and no replay is required; otherwise, <see langword="false"/>.</returns>
    bool AreStatesWithinTolerance(
        in TState predicted,
        in TState authoritative,
        out Vector3 positionError,
        out Quaternion rotationError);
}
