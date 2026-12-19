namespace Aibou.Input;

/// <summary>Identifies one local keyboard/mouse pair or one platform gamepad slot.</summary>
public readonly record struct InputDeviceId
{
    private InputDeviceId(InputDeviceKind kind, int index)
    {
        Kind = kind;
        Index = index;
    }

    /// <summary>Gets the device class.</summary>
    public InputDeviceKind Kind { get; }

    /// <summary>Gets the platform slot number, or zero for keyboard and mouse.</summary>
    public int Index { get; }

    /// <summary>Gets the machine's shared keyboard and mouse device.</summary>
    public static InputDeviceId KeyboardMouse => new(InputDeviceKind.KeyboardMouse, 0);

    /// <summary>Creates an identifier for a platform gamepad slot.</summary>
    /// <param name="index">The zero-based platform slot from 0 through 3.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside 0 through 3.</exception>
    public static InputDeviceId Gamepad(int index)
    {
        if ((uint)index >= 4u)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Gamepad index must be between 0 and 3.");
        }

        return new InputDeviceId(InputDeviceKind.Gamepad, index);
    }

    /// <inheritdoc />
    public override string ToString() => Kind switch
    {
        InputDeviceKind.KeyboardMouse => "KeyboardMouse",
        InputDeviceKind.Gamepad => $"Gamepad{Index}",
        _ => "Invalid"
    };

    internal bool IsValid =>
        (Kind == InputDeviceKind.KeyboardMouse && Index == 0) ||
        (Kind == InputDeviceKind.Gamepad && (uint)Index < 4u);
}
