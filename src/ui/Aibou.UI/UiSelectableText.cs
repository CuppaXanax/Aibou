namespace Aibou.UI;

/// <summary>Retained text that supports keyboard and pointer selection without allowing edits.</summary>
public sealed class UiSelectableText : UiText
{
    private int _selectionStart;
    private int _selectionLength;
    private int _anchor;
    private int _caret;
    private UiColor _selectionColor = UiColor.Blue;
    private UiColor _selectionTextColor = UiColor.White;

    /// <summary>Initializes selectable text.</summary>
    public UiSelectableText()
    {
        Focusable = true;
        AccessibleActions = UiAccessibilityAction.Focus;
    }

    /// <summary>Initializes selectable text with its display string.</summary>
    public UiSelectableText(string text)
        : this()
    {
        Text = text;
    }

    /// <inheritdoc />
    public override string Text
    {
        get => base.Text;
        set
        {
            base.Text = value;
            SetSelectionFromAnchor(Math.Min(_anchor, base.Text.Length), Math.Min(_caret, base.Text.Length));
        }
    }

    /// <summary>Gets the UTF-16 index of the first selected code unit.</summary>
    public int SelectionStart => _selectionStart;

    /// <summary>Gets the number of selected UTF-16 code units.</summary>
    public int SelectionLength => _selectionLength;

    /// <summary>Gets or sets the selection background color.</summary>
    public UiColor SelectionColor
    {
        get => _selectionColor;
        set
        {
            if (_selectionColor != value)
            {
                _selectionColor = value;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the foreground color used for selected text.</summary>
    public UiColor SelectionTextColor
    {
        get => _selectionTextColor;
        set
        {
            if (_selectionTextColor != value)
            {
                _selectionTextColor = value;
                MarkVisualDirty();
            }
        }
    }

    internal int CaretIndex => _caret;
    internal int AnchorIndex => _anchor;

    internal void SetSelectionFromAnchor(int anchor, int caret)
    {
        int boundedAnchor = Math.Clamp(anchor, 0, Text.Length);
        int boundedCaret = Math.Clamp(caret, 0, Text.Length);
        int start = Math.Min(boundedAnchor, boundedCaret);
        int length = Math.Abs(boundedCaret - boundedAnchor);
        if (_anchor != boundedAnchor || _caret != boundedCaret ||
            _selectionStart != start || _selectionLength != length)
        {
            _anchor = boundedAnchor;
            _caret = boundedCaret;
            _selectionStart = start;
            _selectionLength = length;
            MarkVisualDirty();
            MarkSemanticsDirty();
        }
    }

    internal void MoveCaret(bool forward, bool extend)
    {
        int next;
        if (!extend && _selectionLength > 0)
        {
            next = forward ? _selectionStart + _selectionLength : _selectionStart;
        }
        else
        {
            int current = Math.Clamp(_caret, 0, Text.Length);
            int boundary = NormalizeGraphemeBoundary(Text, current, forward);
            next = boundary != current
                ? boundary
                : forward
                    ? NextBoundary(Text, current)
                    : PreviousBoundary(Text, current);
        }

        SetSelectionFromAnchor(extend ? (_selectionLength == 0 ? _caret : _anchor) : next, next);
    }

    internal void SelectAll() => SetSelectionFromAnchor(0, Text.Length);

    private static int NextBoundary(string text, int index) =>
        index >= text.Length ? text.Length : System.Globalization.StringInfo.GetNextTextElementLength(text, index) + index;

    private static int PreviousBoundary(string text, int index)
    {
        if (index <= 0)
        {
            return 0;
        }

        int previous = 0;
        int cursor = 0;
        while (cursor < index)
        {
            previous = cursor;
            cursor += System.Globalization.StringInfo.GetNextTextElementLength(text, cursor);
        }

        return previous;
    }

    private static int NormalizeGraphemeBoundary(string text, int index, bool moveForward)
    {
        int cursor = 0;
        while (cursor < text.Length)
        {
            int next = cursor + System.Globalization.StringInfo.GetNextTextElementLength(text, cursor);
            if (index == cursor || index == next)
            {
                return index;
            }

            if (index < next)
            {
                return moveForward ? next : cursor;
            }

            cursor = next;
        }

        return text.Length;
    }
}
