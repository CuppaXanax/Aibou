namespace Aibou.Platform;

/// <summary>A native editable-text event. Ranges use UTF-16 code-unit indices.</summary>
/// <param name="TreeVersion">The version of the tree that produced this event.</param>
/// <param name="StableId">The target editable node's stable identity.</param>
/// <param name="Text">The complete text after an update or commit; ignored for selection and composition cancellation.</param>
/// <param name="SelectionStart">The selection start in UTF-16 code units.</param>
/// <param name="SelectionLength">The selection length in UTF-16 code units.</param>
/// <param name="CompositionText">The active composition text.</param>
/// <param name="CompositionStart">The composition start in UTF-16 code units.</param>
/// <param name="CompositionLength">The composition length in UTF-16 code units.</param>
/// <param name="Kind">The native edit event kind.</param>
public readonly record struct AccessibilityTextEditEvent(
    ulong TreeVersion,
    Guid StableId,
    string Text,
    int SelectionStart,
    int SelectionLength,
    string CompositionText,
    int CompositionStart,
    int CompositionLength,
    AccessibilityTextEditKind Kind = AccessibilityTextEditKind.Update);
