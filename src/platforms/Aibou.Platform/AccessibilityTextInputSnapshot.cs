namespace Aibou.Platform;

/// <summary>An editable-text session state published to the native host.</summary>
/// <param name="TreeVersion">The version of the tree containing the editable node.</param>
/// <param name="StableId">The editable node's stable identity.</param>
/// <param name="Text">The current text.</param>
/// <param name="SelectionStart">The selection start in UTF-16 code units.</param>
/// <param name="SelectionLength">The selection length in UTF-16 code units.</param>
/// <param name="CompositionText">The active composition text.</param>
/// <param name="CompositionStart">The composition start in UTF-16 code units.</param>
/// <param name="CompositionLength">The composition length in UTF-16 code units.</param>
/// <param name="CaretBounds">The caret bounds in surface-local pixels.</param>
public readonly record struct AccessibilityTextInputSnapshot(
    ulong TreeVersion,
    Guid StableId,
    string Text,
    int SelectionStart,
    int SelectionLength,
    string CompositionText,
    int CompositionStart,
    int CompositionLength,
    AccessibilityRect CaretBounds);
