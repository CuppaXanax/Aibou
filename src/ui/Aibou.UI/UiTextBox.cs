using System.Globalization;
using Aibou.Drawing;
using Aibou.Platform;

namespace Aibou.UI;

/// <summary>A retained editable text field with UTF-16 selection and composition state.</summary>
public class UiTextBox : UiText
{
    private int _selectionStart;
    private int _selectionLength;
    private int _caretIndex;
    private int _anchorIndex;
    private string _compositionText = string.Empty;
    private int _compositionStart;
    private int _compositionLength;
    private bool _isReadOnly;

    /// <summary>Initializes an editable text field.</summary>
    public UiTextBox()
    {
        AccessibleRole = UiAccessibleRole.TextBox;
        AccessibleActions = UiAccessibilityAction.SetValue;
        Focusable = true;
    }

    /// <summary>Initializes an editable text field with initial text.</summary>
    public UiTextBox(string text)
        : this()
    {
        Text = text;
    }

    /// <summary>Gets or sets the text, clamping selection and composition to the resulting UTF-16 length.</summary>
    public override string Text
    {
        get => base.Text;
        set
        {
            string previous = base.Text;
            base.Text = value;
            AccessibleValue = base.Text;
            ClampRanges();
            if (!string.Equals(previous, base.Text, StringComparison.Ordinal))
            {
                EditVersion++;
            }
        }
    }

    /// <summary>Gets or sets whether the field accepts user edits.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly != value)
            {
                _isReadOnly = value;
                AccessibleStates = value
                    ? AccessibleStates | UiAccessibilityState.ReadOnly
                    : AccessibleStates & ~UiAccessibilityState.ReadOnly;
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the selection start as a UTF-16 code-unit index.</summary>
    public int SelectionStart
    {
        get => _selectionStart;
        set => SetSelection(value, _selectionLength);
    }

    /// <summary>Gets or sets the selection length in UTF-16 code units.</summary>
    public int SelectionLength
    {
        get => _selectionLength;
        set => SetSelection(_selectionStart, value);
    }

    /// <summary>Gets the UTF-16 insertion index where subsequent edits are applied.</summary>
    public int CaretIndex => _caretIndex;

    /// <summary>
    /// Selects a UTF-16 range and positions the caret at its logical end.
    /// </summary>
    public void Select(int start, int length) => SetSelection(start, length);

    /// <summary>Gets or sets the active IME composition text.</summary>
    public string CompositionText
    {
        get => _compositionText;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_compositionText, normalized, StringComparison.Ordinal))
            {
                _compositionText = normalized;
                MarkSemanticsDirty();
                MarkVisualDirty();
            }
        }
    }

    /// <summary>Gets or sets the composition start as a UTF-16 code-unit index.</summary>
    public int CompositionStart
    {
        get => _compositionStart;
        set => SetComposition(value, _compositionLength);
    }

    /// <summary>Gets or sets the composition length in UTF-16 code units.</summary>
    public int CompositionLength
    {
        get => _compositionLength;
        set => SetComposition(_compositionStart, value);
    }

    internal bool ApplyNativeEdit(in AccessibilityTextEditEvent edit)
    {
        switch (edit.Kind)
        {
            case AccessibilityTextEditKind.Update:
                Text = edit.Text;
                SetSelection(edit.SelectionStart, edit.SelectionLength);
                CompositionText = edit.CompositionText;
                SetComposition(edit.CompositionStart, edit.CompositionLength);
                return true;

            case AccessibilityTextEditKind.Commit:
                Text = edit.Text;
                SetSelection(edit.SelectionStart, edit.SelectionLength);
                CompositionText = string.Empty;
                SetComposition(0, 0);
                return true;

            case AccessibilityTextEditKind.Selection:
                SetSelection(edit.SelectionStart, edit.SelectionLength);
                return true;

            case AccessibilityTextEditKind.CancelComposition:
                SetSelection(edit.SelectionStart, edit.SelectionLength);
                CompositionText = string.Empty;
                SetComposition(0, 0);
                return true;

            default:
                return false;
        }
    }

    internal AccessibilityRect GetCaretBounds(bool rightToLeft = false)
    {
        if (RetainedGlyphRun is DrawingGlyphRun glyphRun)
        {
            DrawingRect caret = glyphRun.GetCaretBounds(_caretIndex);
            return new AccessibilityRect(
                UiTextRenderer.GetTextOriginX(this, glyphRun, rightToLeft) + caret.X,
                LayoutRect.Y + Padding.Top + UiTextRenderer.GetBaselineOffset(this) + caret.Y,
                Math.Max(1f, EffectiveFontScale),
                Math.Max(1f, caret.Height));
        }

        float charWidth = UiBitmapFont.AdvanceX * EffectiveFontScale;
        float textWidth = UiBitmapFont.MeasureWidth(Text, EffectiveFontScale);
        float textX = rightToLeft
            ? LayoutRect.Right - Padding.Right - textWidth
            : LayoutRect.X + Padding.Left;
        float x = rightToLeft
            ? _caretIndex == Text.Length
                ? textX
                : textX + textWidth - (_caretIndex * charWidth)
            : textX + (_caretIndex * charWidth);
        float y = LayoutRect.Y + Padding.Top;
        return new AccessibilityRect(x, y, Math.Max(1f, EffectiveFontScale), UiBitmapFont.MeasureHeight(EffectiveFontScale));
    }

    internal int EditVersion { get; private set; }

    internal bool IsNativeTextInputActive { get; set; }

    internal void MoveCaret(bool moveForward, bool extendSelection)
    {
        int next;
        if (!extendSelection && _selectionLength > 0)
        {
            next = moveForward ? _selectionStart + _selectionLength : _selectionStart;
        }
        else
        {
            int current = Math.Clamp(_caretIndex, 0, Text.Length);
            int boundary = NormalizeGraphemeBoundary(Text, current, moveForward);
            next = boundary != current
                ? boundary
                : moveForward
                    ? GetNextTextElementEnd(Text, current)
                    : GetPreviousTextElementStart(Text, current);
        }

        int anchor = extendSelection
            ? (_selectionLength == 0 ? _caretIndex : _anchorIndex)
            : next;
        SetSelectionFromAnchor(anchor, next);
    }

    internal void MoveCaretToBoundary(bool toEnd, bool extendSelection)
    {
        int next = toEnd ? Text.Length : 0;
        int anchor = extendSelection
            ? (_selectionLength == 0 ? _caretIndex : _anchorIndex)
            : next;
        SetSelectionFromAnchor(anchor, next);
    }

    internal void SelectAll() => SetSelectionFromAnchor(0, Text.Length);

    internal void ReplaceSelection(string value)
    {
        if (IsReadOnly || string.IsNullOrEmpty(value))
        {
            return;
        }

        string normalized = value.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
        if (normalized.Length == 0)
        {
            return;
        }

        int start = _selectionStart;
        Text = string.Concat(Text.AsSpan(0, start), normalized, Text.AsSpan(start + _selectionLength));
        int caret = start + normalized.Length;
        SetSelectionFromAnchor(caret, caret);
        CompositionText = string.Empty;
        SetComposition(0, 0);
    }

    internal void Delete(bool backward)
    {
        if (IsReadOnly)
        {
            return;
        }

        if (_selectionLength == 0)
        {
            int normalizedCaret = NormalizeGraphemeBoundary(Text, _caretIndex, moveForward: !backward);
            if (normalizedCaret != _caretIndex)
            {
                int start = backward ? normalizedCaret : GetPreviousTextElementStart(Text, normalizedCaret);
                int end = backward ? GetNextTextElementEnd(Text, normalizedCaret) : normalizedCaret;
                SetSelectionFromAnchor(start, end);
            }
            else
            {
                int boundary = backward
                    ? GetPreviousTextElementStart(Text, _caretIndex)
                    : GetNextTextElementEnd(Text, _caretIndex);

                if (boundary == _caretIndex)
                {
                    return;
                }

                SetSelectionFromAnchor(Math.Min(boundary, _caretIndex), Math.Max(boundary, _caretIndex));
            }
        }

        string updated = string.Concat(Text.AsSpan(0, _selectionStart), Text.AsSpan(_selectionStart + _selectionLength));
        int caret = _selectionStart;
        Text = updated;
        SetSelectionFromAnchor(caret, caret);
    }

    internal void SetPointerSelection(int anchor, int caret) => SetSelectionFromAnchor(anchor, caret);

    private void SetSelection(int start, int length)
    {
        int normalizedStart = Math.Clamp(start, 0, Text.Length);
        long requestedEnd = (long)normalizedStart + Math.Max(0, length);
        int end = (int)Math.Clamp(requestedEnd, 0L, Text.Length);
        normalizedStart = NormalizeBoundary(Text, normalizedStart, moveForward: false);
        int normalizedEnd = end == Math.Clamp(start, 0, Text.Length)
            ? normalizedStart
            : NormalizeBoundary(Text, end, moveForward: true);
        int normalizedLength = Math.Max(0, normalizedEnd - normalizedStart);
        if (_selectionStart != normalizedStart || _selectionLength != normalizedLength)
        {
            _selectionStart = normalizedStart;
            _selectionLength = normalizedLength;
            _anchorIndex = normalizedStart;
            _caretIndex = normalizedEnd;
            EditVersion++;
            MarkSemanticsDirty();
            MarkVisualDirty();
        }
        else if (_caretIndex != normalizedEnd || _anchorIndex != normalizedStart)
        {
            _anchorIndex = normalizedStart;
            _caretIndex = normalizedEnd;
            EditVersion++;
            MarkVisualDirty();
        }
    }

    private void SetSelectionFromAnchor(int anchor, int caret)
    {
        int normalizedAnchor = NormalizeBoundary(Text, Math.Clamp(anchor, 0, Text.Length), moveForward: false);
        int normalizedCaret = NormalizeBoundary(Text, Math.Clamp(caret, 0, Text.Length), moveForward: true);
        int start = Math.Min(normalizedAnchor, normalizedCaret);
        int length = Math.Abs(normalizedCaret - normalizedAnchor);
        if (_selectionStart != start || _selectionLength != length ||
            _anchorIndex != normalizedAnchor || _caretIndex != normalizedCaret)
        {
            _selectionStart = start;
            _selectionLength = length;
            _anchorIndex = normalizedAnchor;
            _caretIndex = normalizedCaret;
            EditVersion++;
            MarkSemanticsDirty();
            MarkVisualDirty();
        }
    }

    private void SetComposition(int start, int length)
    {
        int normalizedStart = Math.Clamp(start, 0, Text.Length);
        long requestedEnd = (long)normalizedStart + Math.Max(0, length);
        int end = (int)Math.Clamp(requestedEnd, 0L, Text.Length);
        normalizedStart = NormalizeBoundary(Text, normalizedStart, moveForward: false);
        int normalizedEnd = end == Math.Clamp(start, 0, Text.Length)
            ? normalizedStart
            : NormalizeBoundary(Text, end, moveForward: true);
        int normalizedLength = Math.Max(0, normalizedEnd - normalizedStart);
        if (_compositionStart != normalizedStart || _compositionLength != normalizedLength)
        {
            _compositionStart = normalizedStart;
            _compositionLength = normalizedLength;
            MarkSemanticsDirty();
            MarkVisualDirty();
        }
    }

    private void ClampRanges()
    {
        SetSelection(_selectionStart, _selectionLength);
        SetComposition(_compositionStart, _compositionLength);
    }

    private static int NormalizeBoundary(string text, int index, bool moveForward)
    {
        if (index > 0 && index < text.Length &&
            char.IsHighSurrogate(text[index - 1]) &&
            char.IsLowSurrogate(text[index]))
        {
            return moveForward ? index + 1 : index - 1;
        }

        return index;
    }

    private static int GetPreviousTextElementStart(string text, int index)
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
            cursor += StringInfo.GetNextTextElementLength(text, cursor);
        }

        return previous;
    }

    private static int GetNextTextElementEnd(string text, int index) =>
        index >= text.Length ? text.Length : index + StringInfo.GetNextTextElementLength(text, index);

    private static int NormalizeGraphemeBoundary(string text, int index, bool moveForward)
    {
        int cursor = 0;
        while (cursor < text.Length)
        {
            int next = cursor + StringInfo.GetNextTextElementLength(text, cursor);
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
