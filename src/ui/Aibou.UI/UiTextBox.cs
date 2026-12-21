using Aibou.Platform;

namespace Aibou.UI;

/// <summary>A retained editable text field with UTF-16 selection and composition state.</summary>
public sealed class UiTextBox : UiText
{
    private int _selectionStart;
    private int _selectionLength;
    private string _compositionText = string.Empty;
    private int _compositionStart;
    private int _compositionLength;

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
            base.Text = value;
            AccessibleValue = base.Text;
            ClampRanges();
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

    internal AccessibilityRect GetCaretBounds()
    {
        float charWidth = UiBitmapFont.AdvanceX * Math.Max(1, FontScale);
        float x = LayoutRect.X + Padding.Left + (_selectionStart * charWidth);
        float y = LayoutRect.Y + Padding.Top;
        return new AccessibilityRect(x, y, Math.Max(1f, FontScale), UiBitmapFont.MeasureHeight(FontScale));
    }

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
            MarkSemanticsDirty();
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
}
