namespace Aibou.Platform;

/// <summary>A native request to perform one accessibility action.</summary>
/// <param name="TreeVersion">The version of the tree that produced this request.</param>
/// <param name="StableId">The target node's stable identity.</param>
/// <param name="Action">The requested action.</param>
/// <param name="Value">The value supplied for a set-value action.</param>
public readonly record struct AccessibilityActionRequest(
    ulong TreeVersion,
    Guid StableId,
    PlatformAccessibilityAction Action,
    string? Value = null);
