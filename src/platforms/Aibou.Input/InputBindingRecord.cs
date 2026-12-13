using Aibou.Platform;

namespace Aibou.Input;

/// <summary>
/// Serializable data transfer representation of an <see cref="InputBinding"/> for Native AOT JSON profiles.
/// </summary>
public sealed class InputBindingRecord
{
    /// <summary>Gets or sets the binding kind.</summary>
    public InputBindingKind Kind { get; set; }

    /// <summary>Gets or sets the primary keyboard key.</summary>
    public KeyCode? Key { get; set; }

    /// <summary>Gets or sets the optional modifier key.</summary>
    public KeyCode? ModifierKey { get; set; }

    /// <summary>Gets or sets the mouse button.</summary>
    public MouseButton? MouseButton { get; set; }

    /// <summary>Gets or sets the controller button.</summary>
    public GamepadButtons? GamepadButton { get; set; }

    /// <summary>Gets or sets the controller index.</summary>
    public int? ControllerIndex { get; set; }

    /// <summary>Gets or sets the negative key for 1D composite bindings.</summary>
    public KeyCode? NegativeKey { get; set; }

    /// <summary>Gets or sets the positive key for 1D composite bindings.</summary>
    public KeyCode? PositiveKey { get; set; }

    /// <summary>Gets or sets the upward key for 2D composite bindings.</summary>
    public KeyCode? UpKey { get; set; }

    /// <summary>Gets or sets the downward key for 2D composite bindings.</summary>
    public KeyCode? DownKey { get; set; }

    /// <summary>Gets or sets the leftward key for 2D composite bindings.</summary>
    public KeyCode? LeftKey { get; set; }

    /// <summary>Gets or sets the rightward key for 2D composite bindings.</summary>
    public KeyCode? RightKey { get; set; }

    /// <summary>Gets or sets the sensitivity multiplier for delta or scroll bindings.</summary>
    public float? Scale { get; set; }

    /// <summary>Gets or sets the radial deadzone for analog stick bindings.</summary>
    public float? Deadzone { get; set; }

    /// <summary>Gets or sets the activation threshold for analog trigger bindings.</summary>
    public float? Threshold { get; set; }

    /// <summary>Gets or sets whether diagonal 2D composite vectors are normalized.</summary>
    public bool? Normalize { get; set; }

    /// <summary>Converts a runtime <see cref="InputBinding"/> into a minimal serializable record.</summary>
    public static InputBindingRecord FromBinding(in InputBinding binding)
    {
        var record = new InputBindingRecord { Kind = binding.Kind };
        switch (binding.Kind)
        {
            case InputBindingKind.Key:
                record.Key = binding.Key;
                if (binding.ModifierKey != KeyCode.None)
                {
                    record.ModifierKey = binding.ModifierKey;
                }
                break;

            case InputBindingKind.MouseButton:
                record.MouseButton = binding.MouseButton;
                break;

            case InputBindingKind.MouseDelta:
            case InputBindingKind.MouseScroll:
                record.Scale = binding.Scale;
                break;

            case InputBindingKind.GamepadButton:
                record.GamepadButton = binding.GamepadButton;
                record.ControllerIndex = binding.ControllerIndex;
                break;

            case InputBindingKind.GamepadLeftStick:
            case InputBindingKind.GamepadRightStick:
                record.Deadzone = binding.Deadzone;
                record.ControllerIndex = binding.ControllerIndex;
                break;

            case InputBindingKind.GamepadLeftTrigger:
            case InputBindingKind.GamepadRightTrigger:
                record.Threshold = binding.Threshold;
                record.ControllerIndex = binding.ControllerIndex;
                break;

            case InputBindingKind.Composite1D:
                record.NegativeKey = binding.NegativeKey;
                record.PositiveKey = binding.PositiveKey;
                break;

            case InputBindingKind.Composite2D:
                record.UpKey = binding.UpKey;
                record.DownKey = binding.DownKey;
                record.LeftKey = binding.LeftKey;
                record.RightKey = binding.RightKey;
                record.Normalize = binding.Normalize;
                break;
        }

        return record;
    }

    /// <summary>Converts this serialized record back into a runtime <see cref="InputBinding"/>.</summary>
    public InputBinding ToBinding() => Kind switch
    {
        InputBindingKind.Key => InputBinding.FromKey(
            Key ?? KeyCode.None,
            ModifierKey ?? KeyCode.None),
        InputBindingKind.MouseButton => InputBinding.FromMouseButton(
            MouseButton ?? Platform.MouseButton.Left),
        InputBindingKind.MouseDelta => InputBinding.FromMouseDelta(
            Scale ?? 1f),
        InputBindingKind.MouseScroll => InputBinding.FromMouseScroll(
            Scale ?? 1f),
        InputBindingKind.GamepadButton => InputBinding.FromGamepadButton(
            GamepadButton ?? GamepadButtons.None,
            ControllerIndex ?? 0),
        InputBindingKind.GamepadLeftStick => InputBinding.FromGamepadLeftStick(
            Deadzone ?? 0.15f,
            ControllerIndex ?? 0),
        InputBindingKind.GamepadRightStick => InputBinding.FromGamepadRightStick(
            Deadzone ?? 0.15f,
            ControllerIndex ?? 0),
        InputBindingKind.GamepadLeftTrigger => InputBinding.FromGamepadTrigger(
            left: true,
            threshold: Threshold ?? 0.1f,
            controllerIndex: ControllerIndex ?? 0),
        InputBindingKind.GamepadRightTrigger => InputBinding.FromGamepadTrigger(
            left: false,
            threshold: Threshold ?? 0.1f,
            controllerIndex: ControllerIndex ?? 0),
        InputBindingKind.Composite1D => InputBinding.FromComposite1D(
            NegativeKey ?? KeyCode.None,
            PositiveKey ?? KeyCode.None),
        InputBindingKind.Composite2D => InputBinding.FromComposite2D(
            UpKey ?? KeyCode.None,
            DownKey ?? KeyCode.None,
            LeftKey ?? KeyCode.None,
            RightKey ?? KeyCode.None,
            Normalize ?? true),
        _ => default
    };
}
