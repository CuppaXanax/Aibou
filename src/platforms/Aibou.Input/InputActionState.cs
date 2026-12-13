using System.Numerics;

namespace Aibou.Input;

/// <summary>
/// Represents the evaluated per-frame state of an input action.
/// </summary>
/// <param name="IsDown">True while the action is active during the current frame.</param>
/// <param name="WasPressed">True only on the frame the action transitioned from inactive to active.</param>
/// <param name="WasReleased">True only on the frame the action transitioned from active to inactive.</param>
/// <param name="Value">Scalar action value (0 or 1 for buttons, axis value for 1D axes, or vector magnitude for 2D axes).</param>
/// <param name="Value2D">Two-dimensional action vector for 2D axes, or <see cref="Vector2.Zero"/> for scalar actions.</param>
/// <param name="HoldDurationSeconds">Accumulated duration in seconds that the action has remained continuously active.</param>
public readonly record struct InputActionState(
    bool IsDown,
    bool WasPressed,
    bool WasReleased,
    float Value,
    Vector2 Value2D,
    float HoldDurationSeconds);
