namespace Aibou.Platform;

/// <summary>Native text-edit event kinds.</summary>
public enum AccessibilityTextEditKind
{
    /// <summary>Update text, selection, and composition.</summary>
    Update = 0,
    /// <summary>Commit the current composition.</summary>
    Commit = 1,
    /// <summary>Cancel the current composition.</summary>
    CancelComposition = 2,
    /// <summary>Update selection without changing text or composition.</summary>
    Selection = 3
}
