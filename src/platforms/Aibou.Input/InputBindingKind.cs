namespace Aibou.Input;

/// <summary>
/// Specifies the physical or composite input source evaluated by an <see cref="InputBinding"/>.
/// </summary>
public enum InputBindingKind : byte
{
    /// <summary>A keyboard key with an optional modifier key.</summary>
    Key = 0,

    /// <summary>A standard mouse button.</summary>
    MouseButton = 1,

    /// <summary>Per-frame pointer movement delta.</summary>
    MouseDelta = 2,

    /// <summary>Per-frame mouse scroll wheel delta.</summary>
    MouseScroll = 3,

    /// <summary>A digital game controller button.</summary>
    GamepadButton = 4,

    /// <summary>A game controller left analog stick with radial deadzone.</summary>
    GamepadLeftStick = 5,

    /// <summary>A game controller right analog stick with radial deadzone.</summary>
    GamepadRightStick = 6,

    /// <summary>A game controller left analog trigger with activation threshold.</summary>
    GamepadLeftTrigger = 7,

    /// <summary>A game controller right analog trigger with activation threshold.</summary>
    GamepadRightTrigger = 8,

    /// <summary>A 1D axis composed from negative and positive keyboard keys.</summary>
    Composite1D = 9,

    /// <summary>A 2D vector composed from four directional keyboard keys.</summary>
    Composite2D = 10
}
