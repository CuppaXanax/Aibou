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
    public readonly bool Connected = connected;
    public readonly Vector2 LeftStick = leftStick;
    public readonly Vector2 RightStick = rightStick;
    public readonly float LeftTrigger = leftTrigger;
    public readonly float RightTrigger = rightTrigger;
    public readonly GamepadButtons Buttons = buttons;

    public bool IsPressed(GamepadButtons button) => (Buttons & button) == button;
}
