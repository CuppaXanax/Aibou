namespace Aibou.Platform;

/// <summary>Platform-neutral accessibility actions.</summary>
[Flags]
public enum PlatformAccessibilityAction
{
    /// <summary>No action.</summary>
    None = 0,
    /// <summary>Activate the node.</summary>
    Invoke = 1 << 0,
    /// <summary>Move focus to the node.</summary>
    Focus = 1 << 1,
    /// <summary>Set the node's value.</summary>
    SetValue = 1 << 2
}
