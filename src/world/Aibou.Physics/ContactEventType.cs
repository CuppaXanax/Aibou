namespace Aibou.Physics;

/// <summary>
/// Specifies the lifecycle phase of a physics contact or sensor trigger event.
/// </summary>
public enum ContactEventType : byte
{
    /// <summary>The added option.</summary>
    Added = 0,
    /// <summary>The removed option.</summary>
    Removed = 1
}
