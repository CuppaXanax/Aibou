namespace Aibou.UI;

/// <summary>Identifies actions that an accessible UI element can perform.</summary>
[Flags]
public enum UiAccessibilityAction
{
    /// <summary>No accessibility action.</summary>
    None = 0,

    /// <summary>Activate the element.</summary>
    Invoke = 1 << 0,

    /// <summary>Move keyboard or gamepad focus to the element.</summary>
    Focus = 1 << 1,

    /// <summary>Set the element's accessible value.</summary>
    SetValue = 1 << 2
}
