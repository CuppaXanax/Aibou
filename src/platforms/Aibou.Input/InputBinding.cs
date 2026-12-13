using Aibou.Platform;

namespace Aibou.Input;

/// <summary>
/// Describes a blittable binding from a physical or composite input source to an input action.
/// </summary>
public readonly record struct InputBinding
{
    /// <summary>Gets the binding source kind.</summary>
    public InputBindingKind Kind { get; init; }

    /// <summary>Gets the primary keyboard key for <see cref="InputBindingKind.Key"/> bindings.</summary>
    public KeyCode Key { get; init; }

    /// <summary>Gets the optional modifier key required for <see cref="InputBindingKind.Key"/> bindings.</summary>
    public KeyCode ModifierKey { get; init; }

    /// <summary>Gets the mouse button for <see cref="InputBindingKind.MouseButton"/> bindings.</summary>
    public MouseButton MouseButton { get; init; }

    /// <summary>Gets the controller button for <see cref="InputBindingKind.GamepadButton"/> bindings.</summary>
    public GamepadButtons GamepadButton { get; init; }

    /// <summary>Gets the zero-based controller index for game controller bindings.</summary>
    public int ControllerIndex { get; init; }

    /// <summary>Gets the negative key for <see cref="InputBindingKind.Composite1D"/> bindings.</summary>
    public KeyCode NegativeKey { get; init; }

    /// <summary>Gets the positive key for <see cref="InputBindingKind.Composite1D"/> bindings.</summary>
    public KeyCode PositiveKey { get; init; }

    /// <summary>Gets the upward (+Y) key for <see cref="InputBindingKind.Composite2D"/> bindings.</summary>
    public KeyCode UpKey { get; init; }

    /// <summary>Gets the downward (-Y) key for <see cref="InputBindingKind.Composite2D"/> bindings.</summary>
    public KeyCode DownKey { get; init; }

    /// <summary>Gets the leftward (-X) key for <see cref="InputBindingKind.Composite2D"/> bindings.</summary>
    public KeyCode LeftKey { get; init; }

    /// <summary>Gets the rightward (+X) key for <see cref="InputBindingKind.Composite2D"/> bindings.</summary>
    public KeyCode RightKey { get; init; }

    /// <summary>Gets the sensitivity multiplier for delta and scroll bindings.</summary>
    public float Scale { get; init; }

    /// <summary>Gets the radial deadzone radius in [0, 1) for analog stick bindings.</summary>
    public float Deadzone { get; init; }

    /// <summary>Gets the activation threshold in [0, 1) for analog trigger bindings.</summary>
    public float Threshold { get; init; }

    /// <summary>Gets a value indicating whether diagonal <see cref="InputBindingKind.Composite2D"/> vectors are normalized to unit length.</summary>
    public bool Normalize { get; init; }

    /// <summary>Creates a keyboard key binding with an optional modifier key.</summary>
    public static InputBinding FromKey(KeyCode key, KeyCode modifierKey = KeyCode.None) => new()
    {
        Kind = InputBindingKind.Key,
        Key = key,
        ModifierKey = modifierKey
    };

    /// <summary>Creates a mouse button binding.</summary>
    public static InputBinding FromMouseButton(MouseButton button) => new()
    {
        Kind = InputBindingKind.MouseButton,
        MouseButton = button
    };

    /// <summary>Creates a per-frame mouse delta binding with an optional scale factor.</summary>
    public static InputBinding FromMouseDelta(float scale = 1f) => new()
    {
        Kind = InputBindingKind.MouseDelta,
        Scale = scale
    };

    /// <summary>Creates a per-frame mouse scroll wheel binding with an optional scale factor.</summary>
    public static InputBinding FromMouseScroll(float scale = 1f) => new()
    {
        Kind = InputBindingKind.MouseScroll,
        Scale = scale
    };

    /// <summary>Creates a digital game controller button binding.</summary>
    public static InputBinding FromGamepadButton(GamepadButtons button, int controllerIndex = 0) => new()
    {
        Kind = InputBindingKind.GamepadButton,
        GamepadButton = button,
        ControllerIndex = controllerIndex
    };

    /// <summary>Creates a game controller left analog stick binding with a radial deadzone.</summary>
    public static InputBinding FromGamepadLeftStick(float deadzone = 0.15f, int controllerIndex = 0) => new()
    {
        Kind = InputBindingKind.GamepadLeftStick,
        Deadzone = deadzone,
        ControllerIndex = controllerIndex
    };

    /// <summary>Creates a game controller right analog stick binding with a radial deadzone.</summary>
    public static InputBinding FromGamepadRightStick(float deadzone = 0.15f, int controllerIndex = 0) => new()
    {
        Kind = InputBindingKind.GamepadRightStick,
        Deadzone = deadzone,
        ControllerIndex = controllerIndex
    };

    /// <summary>Creates a game controller left or right analog trigger binding with an activation threshold.</summary>
    public static InputBinding FromGamepadTrigger(bool left, float threshold = 0.1f, int controllerIndex = 0) => new()
    {
        Kind = left ? InputBindingKind.GamepadLeftTrigger : InputBindingKind.GamepadRightTrigger,
        Threshold = threshold,
        ControllerIndex = controllerIndex
    };

    /// <summary>Creates a 1D composite axis binding from negative and positive keyboard keys.</summary>
    public static InputBinding FromComposite1D(KeyCode negativeKey, KeyCode positiveKey) => new()
    {
        Kind = InputBindingKind.Composite1D,
        NegativeKey = negativeKey,
        PositiveKey = positiveKey
    };

    /// <summary>Creates a 2D composite directional binding from four keyboard keys.</summary>
    public static InputBinding FromComposite2D(
        KeyCode up,
        KeyCode down,
        KeyCode left,
        KeyCode right,
        bool normalize = true) => new()
    {
        Kind = InputBindingKind.Composite2D,
        UpKey = up,
        DownKey = down,
        LeftKey = left,
        RightKey = right,
        Normalize = normalize
    };
}
