namespace Aibou.Platform;

/// <summary>Platform-neutral accessibility role.</summary>
public enum PlatformAccessibilityRole
{
    /// <summary>No semantic role.</summary>
    None = 0,
    /// <summary>A structural container.</summary>
    Panel = 1,
    /// <summary>Static text.</summary>
    Text = 2,
    /// <summary>An interactive button.</summary>
    Button = 3,
    /// <summary>An adjustable range.</summary>
    Slider = 4,
    /// <summary>A heading.</summary>
    Heading = 5,
    /// <summary>A navigational link.</summary>
    Link = 6,
    /// <summary>A live region.</summary>
    LiveRegion = 7,
    /// <summary>An editable text field.</summary>
    TextBox = 8
}
