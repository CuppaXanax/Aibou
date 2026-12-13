namespace Aibou.GameTest;

/// <summary>
/// Represents a recorded automated input action or key press captured for deterministic replay artifacts.
/// </summary>
/// <param name="Tick">The integer simulation tick when the input command was scheduled.</param>
/// <param name="Kind">The input command kind (for example <c>PressAction</c>, <c>HoldAction</c>, <c>SetAxis2D</c>, or <c>PressKey</c>).</param>
/// <param name="Target">The action name or key identifier targeted by the input command.</param>
/// <param name="DurationTicks">The duration in simulation ticks, or 0 for persistent state changes.</param>
/// <param name="ValueX">The X component of an analog axis value, or 0 for digital inputs.</param>
/// <param name="ValueY">The Y component of an analog axis value, or 0 for digital inputs.</param>
public readonly record struct GameTestInputRecord(
    int Tick,
    string Kind,
    string Target,
    int DurationTicks,
    float ValueX,
    float ValueY);
