namespace Aibou.UI;

/// <summary>Describes the current state of an accessible UI element.</summary>
[Flags]
public enum UiAccessibilityState
{
    /// <summary>No additional state.</summary>
    None = 0,

    /// <summary>The element cannot currently be interacted with.</summary>
    Disabled = 1 << 0,

    /// <summary>The element currently has keyboard or gamepad focus.</summary>
    Focused = 1 << 1,

    /// <summary>The element is currently hovered by a pointer.</summary>
    Hovered = 1 << 2,

    /// <summary>The element is currently pressed.</summary>
    Pressed = 1 << 3,

    /// <summary>The element is selected.</summary>
    Selected = 1 << 4,

    /// <summary>The element is checked.</summary>
    Checked = 1 << 5,

    /// <summary>The element is expanded.</summary>
    Expanded = 1 << 6,

    /// <summary>The element is collapsed.</summary>
    Collapsed = 1 << 7,

    /// <summary>The element is read-only.</summary>
    ReadOnly = 1 << 8,

    /// <summary>The element is required.</summary>
    Required = 1 << 9,

    /// <summary>The element's current value is invalid.</summary>
    Invalid = 1 << 10,

    /// <summary>The element is busy.</summary>
    Busy = 1 << 11
}
