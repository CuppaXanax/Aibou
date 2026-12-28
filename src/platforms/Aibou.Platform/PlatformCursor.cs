namespace Aibou.Platform;

/// <summary>Specifies the cursor shape requested by a platform window.</summary>
public enum PlatformCursor
{
    /// <summary>Uses the platform's default cursor.</summary>
    Default,
    /// <summary>Uses a pointer cursor for interactive targets.</summary>
    Pointer,
    /// <summary>Uses a text insertion cursor.</summary>
    Text,
    /// <summary>Uses a grab cursor.</summary>
    Grab,
    /// <summary>Uses a grabbing cursor.</summary>
    Grabbing,
    /// <summary>Uses a crosshair cursor.</summary>
    Crosshair,
    /// <summary>Uses a wait cursor.</summary>
    Wait,
    /// <summary>Hides the cursor.</summary>
    None
}
