namespace Aibou.UI;

/// <summary>Single-line editable text input with retained caret, selection, and IME composition state.</summary>
public sealed class UiTextInput : UiTextBox
{
    /// <summary>Initializes an empty text input.</summary>
    public UiTextInput()
    {
    }

    /// <summary>Initializes a text input with initial content.</summary>
    public UiTextInput(string text)
        : base(text)
    {
    }
}
