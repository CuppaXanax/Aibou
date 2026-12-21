namespace Aibou.Platform;

/// <summary>Identifies a platform-provided color-blind filter.</summary>
public enum ColorBlindFilterMode : byte
{
    /// <summary>No color-blind filter is active.</summary>
    None = 0,
    /// <summary>A protanopia filter is active.</summary>
    Protanopia = 1,
    /// <summary>A deuteranopia filter is active.</summary>
    Deuteranopia = 2,
    /// <summary>A tritanopia filter is active.</summary>
    Tritanopia = 3
}
