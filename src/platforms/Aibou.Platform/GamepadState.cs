using System.Numerics;

namespace Aibou.Platform;

/// <summary>
/// Represents a single-frame snapshot of analog sticks, triggers, and digital buttons for a connected controller.
/// </summary>
public readonly struct GamepadState(
    bool connected,
    Vector2 leftStick,
    Vector2 rightStick,
    float leftTrigger,
    float rightTrigger,
    GamepadButtons buttons)
{
    /// <summary>The connected.</summary>
    public readonly bool Connected = connected;
    /// <summary>The left stick.</summary>
    public readonly Vector2 LeftStick = leftStick;
    /// <summary>The right stick.</summary>
    public readonly Vector2 RightStick = rightStick;
    /// <summary>The left trigger.</summary>
    public readonly float LeftTrigger = leftTrigger;
    /// <summary>The right trigger.</summary>
    public readonly float RightTrigger = rightTrigger;
    /// <summary>The buttons.</summary>
    public readonly GamepadButtons Buttons = buttons;

    /// <summary>Determines whether this instance is pressed.</summary>
    public bool IsPressed(GamepadButtons button) => (Buttons & button) == button;
}
