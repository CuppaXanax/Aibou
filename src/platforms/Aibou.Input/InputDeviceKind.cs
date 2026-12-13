namespace Aibou.Input;

/// <summary>
/// Identifies the input device class that most recently drove an active action.
/// </summary>
public enum InputDeviceKind : byte
{
    /// <summary>No input device has produced active input yet.</summary>
    None = 0,

    /// <summary>Keyboard or mouse input.</summary>
    KeyboardMouse = 1,

    /// <summary>Game controller input.</summary>
    Gamepad = 2,

    /// <summary>Programmatically injected virtual action input.</summary>
    Simulated = 3
}
