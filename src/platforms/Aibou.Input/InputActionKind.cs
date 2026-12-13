namespace Aibou.Input;

/// <summary>
/// Specifies the value shape produced by an input action.
/// </summary>
public enum InputActionKind : byte
{
    /// <summary>A digital button action with pressed, held, and released states.</summary>
    Button = 0,

    /// <summary>A one-dimensional signed or unsigned analog axis action.</summary>
    Axis1D = 1,

    /// <summary>A two-dimensional directional or delta vector action.</summary>
    Axis2D = 2
}
