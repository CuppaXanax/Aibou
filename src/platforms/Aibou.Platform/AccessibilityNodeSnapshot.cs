namespace Aibou.Platform;

/// <summary>An immutable node in a platform-neutral retained accessibility hierarchy.</summary>
public sealed class AccessibilityNodeSnapshot
{
    /// <summary>Creates a retained accessibility node snapshot.</summary>
    public AccessibilityNodeSnapshot(
        Guid stableId,
        string id,
        PlatformAccessibilityRole role,
        string label,
        string value,
        PlatformAccessibilityState states,
        PlatformAccessibilityAction actions,
        AccessibilityRect bounds,
        int headingLevel,
        PlatformAccessibilityPoliteness politeness,
        IReadOnlyList<AccessibilityNodeSnapshot>? children = null,
        PlatformAccessibilityFlowDirection flowDirection = PlatformAccessibilityFlowDirection.Unspecified)
    {
        StableId = stableId;
        Id = id ?? string.Empty;
        Role = role;
        Label = label ?? string.Empty;
        Value = value ?? string.Empty;
        States = states;
        Actions = actions;
        Bounds = bounds;
        HeadingLevel = headingLevel;
        Politeness = politeness;
        FlowDirection = flowDirection;
        Children = Array.AsReadOnly(children?.ToArray() ?? Array.Empty<AccessibilityNodeSnapshot>());
    }

    /// <summary>Gets the stable identity for this node across tree updates.</summary>
    public Guid StableId { get; }
    /// <summary>Gets the optional application-defined identifier.</summary>
    public string Id { get; }
    /// <summary>Gets the semantic role.</summary>
    public PlatformAccessibilityRole Role { get; }
    /// <summary>Gets the announced label.</summary>
    public string Label { get; }
    /// <summary>Gets the current value.</summary>
    public string Value { get; }
    /// <summary>Gets the current states.</summary>
    public PlatformAccessibilityState States { get; }
    /// <summary>Gets the supported actions.</summary>
    public PlatformAccessibilityAction Actions { get; }
    /// <summary>Gets the bounds in surface-local pixels.</summary>
    public AccessibilityRect Bounds { get; }
    /// <summary>Gets the heading level, or zero when absent.</summary>
    public int HeadingLevel { get; }
    /// <summary>Gets the live-region announcement priority.</summary>
    public PlatformAccessibilityPoliteness Politeness { get; }
    /// <summary>Gets the resolved horizontal flow direction.</summary>
    public PlatformAccessibilityFlowDirection FlowDirection { get; }
    /// <summary>Gets the ordered retained children.</summary>
    public IReadOnlyList<AccessibilityNodeSnapshot> Children { get; }
}
