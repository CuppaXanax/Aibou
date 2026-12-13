namespace Aibou.Input;

/// <summary>
/// Identifies a registered input action within an <see cref="InputManager"/> using a dense integer index.
/// </summary>
/// <param name="Index">Zero-based index of the registered action, or negative when invalid.</param>
public readonly record struct InputActionId(int Index)
{
    /// <summary>
    /// Gets a value indicating whether this identifier references a valid action index.
    /// </summary>
    public bool IsValid => Index >= 0;

    /// <summary>
    /// Gets the sentinel identifier representing no valid action.
    /// </summary>
    public static InputActionId Invalid => new(-1);
}
