using System.Globalization;
using System.Numerics;
using Aibou.Input;
using Aibou.Platform;

namespace Aibou.GameTest;

/// <summary>
/// Provides a deterministic, ECS-free integer tick loop with virtual input automation, tick scheduling, temporal assertions, and replay artifact recording.
/// </summary>
public sealed class GameTestContext
{
    private readonly List<ScheduledCallback> _scheduled = [];
    private readonly List<ActiveActionHold> _actionHolds = [];
    private readonly List<ActiveKeyHold> _keyHolds = [];
    private readonly Dictionary<InputActionId, Vector2> _persistentAxes2D = [];
    private readonly List<GameTestTimelineEvent> _timeline = [];
    private readonly List<GameTestInputRecord> _inputs = [];
    private readonly List<GameTestEntitySnapshot> _snapshots = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestContext"/> class.
    /// </summary>
    /// <param name="testName">The logical name of the test.</param>
    /// <param name="fixedDeltaTime">The fixed simulation timestep in seconds. Defaults to <c>1f / 60f</c>.</param>
    /// <param name="seed">The deterministic seed for the test run. Defaults to 1337.</param>
    /// <param name="rawInput">Optional pre-configured <see cref="SimulatedInputState"/>; creates a new instance when <see langword="null"/>.</param>
    /// <param name="input">Optional pre-configured <see cref="InputManager"/>; creates a new instance when <see langword="null"/>.</param>
    public GameTestContext(
        string testName = "UnnamedGameTest",
        float fixedDeltaTime = 1f / 60f,
        int seed = 1337,
        SimulatedInputState? rawInput = null,
        InputManager? input = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(testName);
        if (fixedDeltaTime <= 0f || !float.IsFinite(fixedDeltaTime))
        {
            throw new ArgumentOutOfRangeException(nameof(fixedDeltaTime), "FixedDeltaTime must be a finite positive number.");
        }

        TestName = testName;
        FixedDeltaTime = fixedDeltaTime;
        Seed = seed;
        RawInput = rawInput ?? new SimulatedInputState();
        Input = input ?? new InputManager();
    }

    /// <summary>
    /// Gets the logical name of the test.
    /// </summary>
    public string TestName { get; }

    /// <summary>
    /// Gets the current zero-based integer simulation tick.
    /// </summary>
    public int CurrentTick { get; private set; }

    /// <summary>
    /// Gets the fixed simulation timestep in seconds.
    /// </summary>
    public float FixedDeltaTime { get; }

    /// <summary>
    /// Gets the total elapsed simulated time in seconds (<c>CurrentTick * FixedDeltaTime</c>).
    /// </summary>
    public double ElapsedSeconds => CurrentTick * (double)FixedDeltaTime;

    /// <summary>
    /// Gets the deterministic seed configured for this test run.
    /// </summary>
    public int Seed { get; }

    /// <summary>
    /// Gets the virtual hardware input state driven during each tick.
    /// </summary>
    public SimulatedInputState RawInput { get; }

    /// <summary>
    /// Gets the input action manager evaluated on every tick.
    /// </summary>
    public InputManager Input { get; }

    /// <summary>
    /// Gets the chronological list of timeline events recorded during this test.
    /// </summary>
    public IReadOnlyList<GameTestTimelineEvent> Timeline => _timeline;

    /// <summary>
    /// Gets the recorded input automation commands issued during this test.
    /// </summary>
    public IReadOnlyList<GameTestInputRecord> RecordedInputs => _inputs;

    /// <summary>
    /// Gets the entity position snapshots recorded during this test.
    /// </summary>
    public IReadOnlyList<GameTestEntitySnapshot> EntitySnapshots => _snapshots;

    /// <summary>
    /// Raised once per simulation tick after <see cref="InputManager.Update"/> and before <see cref="SimulatedInputState.NextFrame"/>.
    /// </summary>
    public event Action<float>? OnTick;

    /// <summary>
    /// Raised immediately before constructing a failure <see cref="GameTestReplayArtifact"/> so fixtures can capture final world snapshots.
    /// </summary>
    public event Action? OnBeforeFailureSnapshot;

    /// <summary>
    /// Presses a registered digital input action for a single simulation tick.
    /// </summary>
    /// <param name="actionName">The registered input action name.</param>
    public void PressAction(string actionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);
        InputActionId actionId = ResolveActionId(actionName);
        _actionHolds.Add(new ActiveActionHold(actionId, remainingTicks: 1));
        _inputs.Add(new GameTestInputRecord(CurrentTick, "PressAction", actionName, 1, 0f, 0f));
        RecordEvent("Input", $"PressAction('{actionName}')");
    }

    /// <summary>
    /// Holds a registered digital input action down for <paramref name="durationTicks"/> consecutive simulation ticks.
    /// </summary>
    /// <param name="actionName">The registered input action name.</param>
    /// <param name="durationTicks">The number of ticks to hold the action down.</param>
    public void HoldAction(string actionName, int durationTicks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);

        InputActionId actionId = ResolveActionId(actionName);
        _actionHolds.Add(new ActiveActionHold(actionId, durationTicks));
        _inputs.Add(new GameTestInputRecord(CurrentTick, "HoldAction", actionName, durationTicks, 0f, 0f));
        RecordEvent("Input", string.Create(CultureInfo.InvariantCulture, $"HoldAction('{actionName}', {durationTicks} ticks)"));
    }

    /// <summary>
    /// Sets a persistent virtual 2D axis value for a registered input action until changed or reset to <see cref="Vector2.Zero"/>.
    /// </summary>
    /// <param name="actionName">The registered 2D axis action name.</param>
    /// <param name="value">The 2D axis value to inject on subsequent ticks.</param>
    public void SetAxis2D(string actionName, Vector2 value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);
        InputActionId actionId = ResolveActionId(actionName);

        if (value == Vector2.Zero)
        {
            _persistentAxes2D.Remove(actionId);
        }
        else
        {
            _persistentAxes2D[actionId] = value;
        }

        _inputs.Add(new GameTestInputRecord(CurrentTick, "SetAxis2D", actionName, 0, value.X, value.Y));
        RecordEvent("Input", string.Create(CultureInfo.InvariantCulture, $"SetAxis2D('{actionName}', ({value.X:0.###}, {value.Y:0.###}))"));
    }

    /// <summary>
    /// Presses a virtual keyboard key on <see cref="RawInput"/> for <paramref name="durationTicks"/> simulation ticks and then releases it.
    /// </summary>
    /// <param name="key">The keyboard key to press.</param>
    /// <param name="durationTicks">The number of ticks to keep the key held down. Defaults to 1.</param>
    public void PressKey(KeyCode key, int durationTicks = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);

        _keyHolds.Add(new ActiveKeyHold(key, durationTicks));
        _inputs.Add(new GameTestInputRecord(CurrentTick, "PressKey", key.ToString(), durationTicks, 0f, 0f));
        RecordEvent("Input", string.Create(CultureInfo.InvariantCulture, $"PressKey({key}, {durationTicks} ticks)"));
    }

    /// <summary>
    /// Schedules <paramref name="action"/> to execute after <paramref name="tickOffset"/> simulation ticks from <see cref="CurrentTick"/>.
    /// </summary>
    /// <param name="tickOffset">The non-negative tick offset relative to <see cref="CurrentTick"/>.</param>
    /// <param name="action">The callback to execute.</param>
    public void ScheduleAt(int tickOffset, Action action)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tickOffset);
        ArgumentNullException.ThrowIfNull(action);

        _scheduled.Add(new ScheduledCallback(CurrentTick + tickOffset, action));
    }

    /// <summary>
    /// Advances the deterministic simulation loop by exactly <paramref name="count"/> ticks.
    /// </summary>
    /// <param name="count">The non-negative number of ticks to execute.</param>
    public void AdvanceTicks(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        for (int i = 0; i < count; i++)
        {
            StepOneTick();
        }
    }

    /// <summary>
    /// Advances the deterministic simulation loop by enough ticks to cover <paramref name="seconds"/> of simulated time.
    /// </summary>
    /// <param name="seconds">The non-negative simulated duration in seconds.</param>
    public void AdvanceSeconds(float seconds)
    {
        if (seconds < 0f || !float.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Seconds must be a finite non-negative number.");
        }

        if (seconds == 0f)
        {
            return;
        }

        int ticks = (int)MathF.Ceiling(seconds / FixedDeltaTime);
        AdvanceTicks(ticks);
    }

    /// <summary>
    /// Advances the simulation tick-by-tick until <paramref name="predicate"/> returns <see langword="true"/> or <paramref name="timeoutTicks"/> elapses.
    /// </summary>
    /// <param name="predicate">The completion condition to evaluate.</param>
    /// <param name="timeoutTicks">The maximum number of ticks to wait before throwing <see cref="GameTestFailureException"/>. Defaults to 300.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    /// <exception cref="GameTestFailureException">The predicate did not become <see langword="true"/> within <paramref name="timeoutTicks"/>.</exception>
    public void SucceedWhen(Func<bool> predicate, int timeoutTicks = 300, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutTicks);

        if (predicate())
        {
            RecordEvent("Assert", message ?? "SucceedWhen satisfied immediately.");
            return;
        }

        for (int i = 0; i < timeoutTicks; i++)
        {
            StepOneTick();
            if (predicate())
            {
                RecordEvent("Assert", message ?? string.Create(CultureInfo.InvariantCulture, $"SucceedWhen satisfied at tick {CurrentTick}."));
                return;
            }
        }

        string reason = string.IsNullOrWhiteSpace(message)
            ? string.Create(CultureInfo.InvariantCulture, $"SucceedWhen condition was not met within {timeoutTicks} ticks.")
            : string.Create(CultureInfo.InvariantCulture, $"{message} (timed out after {timeoutTicks} ticks)");

        throw CreateFailure(reason);
    }

    /// <summary>
    /// Asserts that <paramref name="invariant"/> remains <see langword="true"/> immediately and across <paramref name="forTicks"/> consecutive simulation ticks.
    /// </summary>
    /// <param name="invariant">The invariant predicate that must never become <see langword="false"/>.</param>
    /// <param name="forTicks">The number of ticks to evaluate the invariant.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    /// <exception cref="GameTestFailureException">The invariant returned <see langword="false"/>.</exception>
    public void AssertAlways(Func<bool> invariant, int forTicks, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(invariant);
        ArgumentOutOfRangeException.ThrowIfNegative(forTicks);

        if (!invariant())
        {
            string initialReason = string.IsNullOrWhiteSpace(message)
                ? "AssertAlways invariant failed before stepping."
                : message;
            throw CreateFailure(initialReason);
        }

        for (int i = 0; i < forTicks; i++)
        {
            StepOneTick();
            if (!invariant())
            {
                string reason = string.IsNullOrWhiteSpace(message)
                    ? string.Create(CultureInfo.InvariantCulture, $"AssertAlways invariant failed at tick {CurrentTick}.")
                    : message;
                throw CreateFailure(reason);
            }
        }

        RecordEvent("Assert", string.Create(CultureInfo.InvariantCulture, $"AssertAlways held for {forTicks} ticks."));
    }

    /// <summary>
    /// Asserts that <paramref name="forbidden"/> remains <see langword="false"/> immediately and across <paramref name="forTicks"/> consecutive simulation ticks.
    /// </summary>
    /// <param name="forbidden">The forbidden condition that must never become <see langword="true"/>.</param>
    /// <param name="forTicks">The number of ticks to evaluate the condition.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    /// <exception cref="GameTestFailureException">The forbidden condition returned <see langword="true"/>.</exception>
    public void AssertNever(Func<bool> forbidden, int forTicks, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(forbidden);
        ArgumentOutOfRangeException.ThrowIfNegative(forTicks);

        if (forbidden())
        {
            string initialReason = string.IsNullOrWhiteSpace(message)
                ? "AssertNever forbidden condition triggered before stepping."
                : message;
            throw CreateFailure(initialReason);
        }

        for (int i = 0; i < forTicks; i++)
        {
            StepOneTick();
            if (forbidden())
            {
                string reason = string.IsNullOrWhiteSpace(message)
                    ? string.Create(CultureInfo.InvariantCulture, $"AssertNever forbidden condition triggered at tick {CurrentTick}.")
                    : message;
                throw CreateFailure(reason);
            }
        }

        RecordEvent("Assert", string.Create(CultureInfo.InvariantCulture, $"AssertNever held for {forTicks} ticks."));
    }

    /// <summary>
    /// Appends a diagnostic event at <see cref="CurrentTick"/> to the test timeline.
    /// </summary>
    /// <param name="category">The event category.</param>
    /// <param name="message">The event message.</param>
    public void RecordEvent(string category, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentNullException.ThrowIfNull(message);

        _timeline.Add(new GameTestTimelineEvent(CurrentTick, category, message));
    }

    /// <summary>
    /// Appends an entity position snapshot to the replay artifact buffer.
    /// </summary>
    /// <param name="snapshot">The entity snapshot to record.</param>
    public void RecordEntitySnapshot(GameTestEntitySnapshot snapshot)
    {
        _snapshots.Add(snapshot);
    }

    /// <summary>
    /// Builds a serializable <see cref="GameTestReplayArtifact"/> containing all recorded timeline events, input commands, and entity snapshots.
    /// </summary>
    /// <param name="passed"><see langword="true"/> if the test passed; otherwise, <see langword="false"/>.</param>
    /// <param name="failureMessage">Optional failure reason when <paramref name="passed"/> is <see langword="false"/>.</param>
    /// <returns>A newly constructed <see cref="GameTestReplayArtifact"/>.</returns>
    public GameTestReplayArtifact BuildReplayArtifact(bool passed, string? failureMessage = null)
    {
        return new GameTestReplayArtifact
        {
            Version = 1,
            TestName = TestName,
            Seed = Seed,
            FixedDeltaTime = FixedDeltaTime,
            Passed = passed,
            TotalTicks = CurrentTick,
            FailureMessage = failureMessage,
            Timeline = new List<GameTestTimelineEvent>(_timeline),
            Inputs = new List<GameTestInputRecord>(_inputs),
            EntitySnapshots = new List<GameTestEntitySnapshot>(_snapshots),
        };
    }

    private void StepOneTick()
    {
        ExecuteScheduledCallbacks();
        ApplyActiveInputs();

        Input.Update(RawInput, FixedDeltaTime);
        OnTick?.Invoke(FixedDeltaTime);
        RawInput.NextFrame();

        CurrentTick++;
    }

    private void ExecuteScheduledCallbacks()
    {
        if (_scheduled.Count == 0)
        {
            return;
        }

        // Snapshot due callbacks so callbacks may safely schedule additional future callbacks.
        List<Action>? due = null;
        for (int i = _scheduled.Count - 1; i >= 0; i--)
        {
            if (_scheduled[i].TargetTick <= CurrentTick)
            {
                due ??= [];
                due.Add(_scheduled[i].Callback);
                _scheduled.RemoveAt(i);
            }
        }

        if (due is not null)
        {
            for (int i = due.Count - 1; i >= 0; i--)
            {
                due[i]();
            }
        }
    }

    private void ApplyActiveInputs()
    {
        foreach (KeyValuePair<InputActionId, Vector2> kvp in _persistentAxes2D)
        {
            Input.InjectAxis2D(kvp.Key, kvp.Value);
        }

        for (int i = _actionHolds.Count - 1; i >= 0; i--)
        {
            ActiveActionHold hold = _actionHolds[i];
            if (hold.RemainingTicks > 0)
            {
                Input.InjectButton(hold.ActionId, down: true);
                hold.RemainingTicks--;
                _actionHolds[i] = hold;
            }
            else
            {
                _actionHolds.RemoveAt(i);
            }
        }

        for (int i = _keyHolds.Count - 1; i >= 0; i--)
        {
            ActiveKeyHold hold = _keyHolds[i];
            if (hold.RemainingTicks > 0)
            {
                RawInput.SetKey(hold.Key, down: true);
                hold.RemainingTicks--;
                _keyHolds[i] = hold;
            }
            else
            {
                RawInput.SetKey(hold.Key, down: false);
                _keyHolds.RemoveAt(i);
            }
        }
    }

    private InputActionId ResolveActionId(string actionName)
    {
        if (!Input.TryGetActionId(actionName, out InputActionId id))
        {
            throw new KeyNotFoundException($"No input action named '{actionName}' is registered in GameTestContext.Input.");
        }

        return id;
    }

    private GameTestFailureException CreateFailure(string reason)
    {
        RecordEvent("Failure", reason);
        OnBeforeFailureSnapshot?.Invoke();
        GameTestReplayArtifact artifact = BuildReplayArtifact(passed: false, failureMessage: reason);
        return new GameTestFailureException(TestName, CurrentTick, reason, artifact);
    }

    private readonly struct ScheduledCallback(int targetTick, Action callback)
    {
        public readonly int TargetTick = targetTick;
        public readonly Action Callback = callback;
    }

    private struct ActiveActionHold(InputActionId actionId, int remainingTicks)
    {
        public readonly InputActionId ActionId = actionId;
        public int RemainingTicks = remainingTicks;
    }

    private struct ActiveKeyHold(KeyCode key, int remainingTicks)
    {
        public readonly KeyCode Key = key;
        public int RemainingTicks = remainingTicks;
    }
}
