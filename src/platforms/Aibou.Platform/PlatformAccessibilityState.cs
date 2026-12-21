namespace Aibou.Platform;

/// <summary>Platform-neutral accessibility states.</summary>
[Flags]
public enum PlatformAccessibilityState
{
    /// <summary>No additional state.</summary>
    None = 0,
    /// <summary>The node cannot currently be interacted with.</summary>
    Disabled = 1 << 0,
    /// <summary>The node currently has keyboard or gamepad focus.</summary>
    Focused = 1 << 1,
    /// <summary>The node is hovered.</summary>
    Hovered = 1 << 2,
    /// <summary>The node is pressed.</summary>
    Pressed = 1 << 3,
    /// <summary>The node is selected.</summary>
    Selected = 1 << 4,
    /// <summary>The node is checked.</summary>
    Checked = 1 << 5,
    /// <summary>The node is expanded.</summary>
    Expanded = 1 << 6,
    /// <summary>The node is collapsed.</summary>
    Collapsed = 1 << 7,
    /// <summary>The node is read-only.</summary>
    ReadOnly = 1 << 8,
    /// <summary>The node is required.</summary>
    Required = 1 << 9,
    /// <summary>The node's value is invalid.</summary>
    Invalid = 1 << 10,
    /// <summary>The node is busy.</summary>
    Busy = 1 << 11
}
