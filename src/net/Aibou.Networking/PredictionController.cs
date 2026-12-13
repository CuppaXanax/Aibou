using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Client-side prediction and server-authoritative reconciliation controller storing a fixed ring of <c>(NetTick, TInput, TState)</c> frames.
/// On authoritative server snapshot arrival, compares quantized states and performs deterministic replay of unacknowledged inputs only when diverged, accumulating smooth visual error deltas with zero steady-state allocations.
/// </summary>
/// <typeparam name="TInput">The unmanaged player input type.</typeparam>
/// <typeparam name="TState">The unmanaged predicted simulation state type.</typeparam>
public sealed class PredictionController<TInput, TState>
    where TInput : unmanaged
    where TState : unmanaged
{
    private readonly IPredictedSimulation<TInput, TState> _simulation;
    private readonly int _mask;
    private readonly NetTick[] _ticks;
    private readonly TInput[] _inputs;
    private readonly TState[] _states;
    private readonly bool[] _valid;
    private TState _currentState;
    private bool _hasAuthoritativeTick;

    /// <summary>
    /// Initializes a new instance of the <see cref="PredictionController{TInput, TState}"/> class.
    /// </summary>
    /// <param name="simulation">The deterministic simulation implementation.</param>
    /// <param name="fixedDeltaTime">The fixed timestep duration in seconds.</param>
    /// <param name="capacity">The power-of-two ring capacity (minimum 16). Defaults to 128.</param>
    public PredictionController(
        IPredictedSimulation<TInput, TState> simulation,
        float fixedDeltaTime,
        int capacity = 128)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (fixedDeltaTime <= 0f || !float.IsFinite(fixedDeltaTime))
        {
            throw new ArgumentOutOfRangeException(nameof(fixedDeltaTime), "fixedDeltaTime must be finite and positive.");
        }

        if (capacity < 16 || (capacity & (capacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be a power of two and at least 16.");
        }

        _simulation = simulation;
        FixedDeltaTime = fixedDeltaTime;
        Capacity = capacity;
        _mask = capacity - 1;
        _ticks = new NetTick[capacity];
        _inputs = new TInput[capacity];
        _states = new TState[capacity];
        _valid = new bool[capacity];
        VisualRotationError = Quaternion.Identity;
        TeleportSnapThresholdMeters = 2.0f;
    }

    /// <summary>
    /// Gets the fixed simulation timestep in seconds.
    /// </summary>
    public float FixedDeltaTime { get; }

    /// <summary>
    /// Gets the fixed ring capacity.
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// Gets the latest predicted <see cref="NetTick"/>.
    /// </summary>
    public NetTick CurrentTick { get; private set; }

    /// <summary>
    /// Gets the current predicted simulation state.
    /// </summary>
    public TState CurrentState => _currentState;

    /// <summary>
    /// Gets the latest authoritative server <see cref="NetTick"/> reconciled.
    /// </summary>
    public NetTick LastAuthoritativeTick { get; private set; }

    /// <summary>
    /// Gets the total number of reconciliation replays triggered due to divergence.
    /// </summary>
    public long ReconciliationCount { get; private set; }

    /// <summary>
    /// Gets the cumulative number of ticks replayed during reconciliations.
    /// </summary>
    public long TotalReplayedTicks { get; private set; }

    /// <summary>
    /// Gets the number of mispredictions detected since initialization or the last <see cref="ResetTelemetry"/> call.
    /// </summary>
    public long MispredictionCount { get; private set; }

    /// <summary>
    /// Gets the Euclidean position correction magnitude in meters from the most recent misprediction.
    /// </summary>
    public float LastCorrectionMagnitude { get; private set; }

    /// <summary>
    /// Gets the maximum Euclidean position correction magnitude in meters observed since initialization or the last <see cref="ResetTelemetry"/> call.
    /// </summary>
    public float MaxCorrectionMagnitude { get; private set; }

    /// <summary>
    /// Gets the cumulative sum of Euclidean position correction magnitudes in meters since initialization or the last <see cref="ResetTelemetry"/> call.
    /// </summary>
    public double TotalCorrectionMagnitude { get; private set; }

    /// <summary>
    /// Resets the prediction error telemetry counters (<see cref="MispredictionCount"/>, <see cref="LastCorrectionMagnitude"/>, <see cref="MaxCorrectionMagnitude"/>, and <see cref="TotalCorrectionMagnitude"/>) to zero without allocating.
    /// </summary>
    public void ResetTelemetry()
    {
        MispredictionCount = 0;
        LastCorrectionMagnitude = 0f;
        MaxCorrectionMagnitude = 0f;
        TotalCorrectionMagnitude = 0.0;
    }

    /// <summary>
    /// Gets a value indicating whether the controller is currently replaying historical inputs during reconciliation.
    /// </summary>
    public bool IsResimulating { get; private set; }

    /// <summary>
    /// Gets the current visual position error offset awaiting exponential decay.
    /// </summary>
    public Vector3 VisualPositionError { get; private set; }

    /// <summary>
    /// Gets the current visual rotation error offset awaiting exponential decay.
    /// </summary>
    public Quaternion VisualRotationError { get; private set; }

    /// <summary>
    /// Gets or sets the error distance in meters above which visual smoothing snaps immediately instead of decaying. Defaults to 2.0 meters.
    /// </summary>
    public float TeleportSnapThresholdMeters { get; set; }

    /// <summary>
    /// Initializes the prediction ring with a starting tick and authoritative initial state.
    /// </summary>
    public void Initialize(NetTick startTick, in TState initialState)
    {
        Array.Clear(_valid);
        _simulation.QuantizeState(in initialState, out TState quantized);

        int slot = (int)(startTick.Value & (uint)_mask);
        _ticks[slot] = startTick;
        _inputs[slot] = default;
        _states[slot] = quantized;
        _valid[slot] = true;

        CurrentTick = startTick;
        _currentState = quantized;
        LastAuthoritativeTick = startTick;
        _hasAuthoritativeTick = true;
        VisualPositionError = Vector3.Zero;
        VisualRotationError = Quaternion.Identity;
        ReconciliationCount = 0;
        TotalReplayedTicks = 0;
        ResetTelemetry();
    }

    /// <summary>
    /// Advances local prediction by one tick using <paramref name="input"/> and records <c>(tick, input, quantizedState)</c> in the history ring.
    /// </summary>
    public TState PredictTick(NetTick tick, in TInput input)
    {
        _simulation.Step(in _currentState, in input, FixedDeltaTime, out TState stepped);
        _simulation.QuantizeState(in stepped, out TState quantized);

        int slot = (int)(tick.Value & (uint)_mask);
        _ticks[slot] = tick;
        _inputs[slot] = input;
        _states[slot] = quantized;
        _valid[slot] = true;

        CurrentTick = tick;
        _currentState = quantized;
        return quantized;
    }

    /// <summary>
    /// Attempts to retrieve the stored predicted state for <paramref name="tick"/>.
    /// </summary>
    public bool TryGetPredictedState(NetTick tick, out TState state)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        if (_valid[slot] && _ticks[slot] == tick)
        {
            state = _states[slot];
            return true;
        }

        state = default;
        return false;
    }

    /// <summary>
    /// Reconciles local prediction against an authoritative server snapshot for <paramref name="serverTick"/>.
    /// If the quantized predicted state at <paramref name="serverTick"/> matches <paramref name="serverState"/> within tolerance, performs zero replays and returns <see langword="false"/>.
    /// Otherwise restores <paramref name="serverState"/>, replays all unacknowledged inputs through <see cref="CurrentTick"/>, records the visual error delta, and increments <see cref="ReconciliationCount"/>.
    /// </summary>
    /// <returns><see langword="true"/> if divergence occurred and reconciliation replay was executed; otherwise, <see langword="false"/>.</returns>
    public bool Reconcile(NetTick serverTick, in TState serverState)
    {
        if (_hasAuthoritativeTick && serverTick.Difference(LastAuthoritativeTick) < 0)
        {
            return false;
        }

        LastAuthoritativeTick = serverTick;
        _hasAuthoritativeTick = true;

        _simulation.QuantizeState(in serverState, out TState qServer);

        int serverSlot = (int)(serverTick.Value & (uint)_mask);
        if (_valid[serverSlot] && _ticks[serverSlot] == serverTick)
        {
            if (_simulation.AreStatesWithinTolerance(in _states[serverSlot], in qServer, out _, out _))
            {
                return false;
            }
        }

        TState previousCurrentState = _currentState;
        int unackedTicks = CurrentTick.Difference(serverTick);

        // N1: If unacknowledged ticks exceed ring capacity (e.g. server freeze / prolonged stall),
        // hard-snap to authoritative serverState and reset the ring cleanly without corruption.
        if (unackedTicks >= Capacity)
        {
            Array.Clear(_valid);
            _ticks[serverSlot] = serverTick;
            _inputs[serverSlot] = default;
            _states[serverSlot] = qServer;
            _valid[serverSlot] = true;
            CurrentTick = serverTick;
            _currentState = qServer;
            VisualPositionError = Vector3.Zero;
            VisualRotationError = Quaternion.Identity;
            _simulation.AreStatesWithinTolerance(in previousCurrentState, in _currentState, out Vector3 snapDelta, out _);
            RecordMispredictionTelemetry(snapDelta.Length());
            ReconciliationCount++;
            return true;
        }

        TInput lastValidInput = (_valid[serverSlot] && _ticks[serverSlot] == serverTick)
            ? _inputs[serverSlot]
            : default;

        // Restore authoritative state at serverTick.
        _ticks[serverSlot] = serverTick;
        _states[serverSlot] = qServer;
        _valid[serverSlot] = true;

        TState replayState = qServer;
        if (unackedTicks > 0)
        {
            IsResimulating = true;
            try
            {
                for (int i = 1; i <= unackedTicks; i++)
                {
                    NetTick replayTick = serverTick.Add((uint)i);
                    int slot = (int)(replayTick.Value & (uint)_mask);
                    TInput inputToReplay;
                    if (_valid[slot] && _ticks[slot] == replayTick)
                    {
                        inputToReplay = _inputs[slot];
                        lastValidInput = inputToReplay;
                    }
                    else
                    {
                        // N1: Repeat last valid input across missing gaps (matching server NetInputBuffer.TryConsume).
                        inputToReplay = lastValidInput;
                        _ticks[slot] = replayTick;
                        _inputs[slot] = inputToReplay;
                        _valid[slot] = true;
                    }

                    _simulation.Step(in replayState, in inputToReplay, FixedDeltaTime, out TState stepped);
                    _simulation.QuantizeState(in stepped, out replayState);
                    _states[slot] = replayState;
                    TotalReplayedTicks++;
                }
            }
            finally
            {
                IsResimulating = false;
            }
        }
        else if (unackedTicks < 0)
        {
            CurrentTick = serverTick;
        }

        _currentState = replayState;

        // Compute visual error delta between the previously displayed state and the reconciled state.
        _simulation.AreStatesWithinTolerance(in previousCurrentState, in _currentState, out Vector3 posDelta, out Quaternion rotDelta);
        RecordMispredictionTelemetry(posDelta.Length());
        Vector3 combinedPos = VisualPositionError + posDelta;
        if (combinedPos.Length() > TeleportSnapThresholdMeters)
        {
            VisualPositionError = Vector3.Zero;
            VisualRotationError = Quaternion.Identity;
        }
        else
        {
            VisualPositionError = combinedPos;
            Quaternion combinedRot = rotDelta * VisualRotationError;
            VisualRotationError = combinedRot.LengthSquared() > 1e-6f
                ? Quaternion.Normalize(combinedRot)
                : Quaternion.Identity;
        }

        ReconciliationCount++;
        return true;
    }

    /// <summary>
    /// Smoothly decays <see cref="VisualPositionError"/> and <see cref="VisualRotationError"/> toward zero/identity using exponential decay.
    /// </summary>
    public void DecayVisualError(float deltaTime, float positionTauSeconds = 0.1f, float rotationTauSeconds = 0.08f)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return;
        }

        if (positionTauSeconds > 1e-5f)
        {
            float factor = MathF.Exp(-deltaTime / positionTauSeconds);
            VisualPositionError *= factor;
            if (VisualPositionError.LengthSquared() < 1e-8f)
            {
                VisualPositionError = Vector3.Zero;
            }
        }
        else
        {
            VisualPositionError = Vector3.Zero;
        }

        if (rotationTauSeconds > 1e-5f)
        {
            float t = 1f - MathF.Exp(-deltaTime / rotationTauSeconds);
            VisualRotationError = Quaternion.Slerp(VisualRotationError, Quaternion.Identity, t);
        }
        else
        {
            VisualRotationError = Quaternion.Identity;
        }
    }

    private void RecordMispredictionTelemetry(float magnitude)
    {
        float safeMag = float.IsFinite(magnitude) && magnitude >= 0f ? magnitude : 0f;
        MispredictionCount++;
        LastCorrectionMagnitude = safeMag;
        if (safeMag > MaxCorrectionMagnitude)
        {
            MaxCorrectionMagnitude = safeMag;
        }

        TotalCorrectionMagnitude += safeMag;
    }
}
