namespace Aibou.Platform;

/// <summary>
/// Represents digital button flags on a standard game controller.
/// </summary>
[Flags]
public enum GamepadButtons : ushort
{
    /// <summary>The none option.</summary>
    None = 0,
    /// <summary>The d pad up option.</summary>
    DPadUp = 0x0001,
    /// <summary>The d pad down option.</summary>
    DPadDown = 0x0002,
    /// <summary>The d pad left option.</summary>
    DPadLeft = 0x0004,
    /// <summary>The d pad right option.</summary>
    DPadRight = 0x0008,
    /// <summary>The start option.</summary>
    Start = 0x0010,
    /// <summary>The back option.</summary>
    Back = 0x0020,
    /// <summary>The left thumb option.</summary>
    LeftThumb = 0x0040,
    /// <summary>The right thumb option.</summary>
    RightThumb = 0x0080,
    /// <summary>The left shoulder option.</summary>
    LeftShoulder = 0x0100,
    /// <summary>The right shoulder option.</summary>
    RightShoulder = 0x0200,
    /// <summary>The a option.</summary>
    A = 0x1000,
    /// <summary>The b option.</summary>
    B = 0x2000,
    /// <summary>The x option.</summary>
    X = 0x4000,
    /// <summary>The y option.</summary>
    Y = 0x8000
}
