using Aibou.Platform;
using Aibou.Surfaces;
using R3;

namespace Aibou.UI;

internal sealed class UiTextInputController : IDisposable
{
    private readonly UiSurfaceHost _host;
    private readonly IDisposable _focusChangedSubscription;
    private UiButton? _hoveredButton;
    private UiButton? _pressedButton;
    private UiElement? _dragSelectingText;
    private int _dragAnchor;
    private int _focusGeneration;
    private int _pasteRequestVersion;
    private Task _clipboardTask = Task.CompletedTask;

    public UiTextInputController(UiSurfaceHost host)
    {
        _host = host;
        _focusChangedSubscription = host.FocusManager.FocusChanged.Subscribe(_ => _focusGeneration++);
    }

    private SurfaceKeyModifiers CurrentModifiers { get; set; }

    public void HandlePointerEvent(SurfacePointerEvent e)
    {
        UiElement? hit = HitTest(_host.Root, e.LocalX, e.LocalY);
        UiButton? hitButton = hit as UiButton;

        if (!ReferenceEquals(_hoveredButton, hitButton))
        {
            if (_hoveredButton is not null)
            {
                _hoveredButton.IsHovered = false;
            }

            _hoveredButton = hitButton;
            if (_hoveredButton is not null)
            {
                _hoveredButton.IsHovered = true;
            }
        }

        if (e.Kind == SurfacePointerEventKind.Down && e.Button == MouseButton.Left)
        {
            _dragSelectingText = null;
            if (_pressedButton is not null)
            {
                _pressedButton.IsPressed = false;
            }

            _pressedButton = hitButton is { Enabled: true } ? hitButton : null;
            if (_pressedButton is not null)
            {
                _pressedButton.IsPressed = true;
                _host.FocusManager.SetFocus(_pressedButton);
            }
            else if (hit is UiTextBox or UiSelectableText)
            {
                if (hit.Focusable)
                {
                    _host.FocusManager.SetFocus(hit);
                }

                if (hit.Enabled)
                {
                    int index = UiTextRenderer.GetTextIndexAt((UiText)hit, e.LocalX, e.LocalY, _host.TextShaper);
                    bool extend = (CurrentModifiers & SurfaceKeyModifiers.Shift) != 0;
                    if (hit is UiTextBox textBox)
                    {
                        _dragAnchor = extend && textBox.SelectionLength > 0
                            ? (textBox.CaretIndex == textBox.SelectionStart
                                ? textBox.SelectionStart + textBox.SelectionLength
                                : textBox.SelectionStart)
                            : (extend ? textBox.CaretIndex : index);
                        textBox.SetPointerSelection(_dragAnchor, index);
                    }
                    else if (hit is UiSelectableText selectable)
                    {
                        _dragAnchor = extend && selectable.SelectionLength > 0
                            ? (selectable.CaretIndex == selectable.SelectionStart
                                ? selectable.SelectionStart + selectable.SelectionLength
                                : selectable.SelectionStart)
                            : (extend ? selectable.CaretIndex : index);
                        selectable.SetSelectionFromAnchor(_dragAnchor, index);
                    }

                    _dragSelectingText = hit;
                }
            }
            else if (hit is not null && hit.Enabled && hit.Focusable)
            {
                _host.FocusManager.SetFocus(hit);
            }
        }
        else if (e.Kind == SurfacePointerEventKind.Up && e.Button == MouseButton.Left)
        {
            _dragSelectingText = null;
            UiButton? pressed = _pressedButton;
            _pressedButton = null;
            if (pressed is not null)
            {
                pressed.IsPressed = false;
                if (_host.IsAvailableDescendant(pressed) && pressed.LayoutRect.Contains(e.LocalX, e.LocalY))
                {
                    pressed.Click();
                }
            }
        }
        else if (e.Kind == SurfacePointerEventKind.Move && _dragSelectingText is not null)
        {
            if (!_host.IsAvailableDescendant(_dragSelectingText))
            {
                _dragSelectingText = null;
                return;
            }

            int index = UiTextRenderer.GetTextIndexAt((UiText)_dragSelectingText, e.LocalX, e.LocalY, _host.TextShaper);
            if (_dragSelectingText is UiTextBox textBox)
            {
                textBox.SetPointerSelection(_dragAnchor, index);
            }
            else if (_dragSelectingText is UiSelectableText selectable)
            {
                selectable.SetSelectionFromAnchor(_dragAnchor, index);
            }
        }
    }

    public void HandleKeyEvent(SurfaceKeyEvent e)
    {
        CurrentModifiers = e.Modifiers;
        if (!e.IsDown)
        {
            return;
        }

        bool control = (e.Modifiers & (SurfaceKeyModifiers.Control | SurfaceKeyModifiers.Meta)) != 0;
        bool shift = (e.Modifiers & SurfaceKeyModifiers.Shift) != 0;
        if (control && e.Key == KeyCode.F)
        {
            _host.OpenFind();
            return;
        }

        if (_host.IsFindOpen)
        {
            if (e.Key == KeyCode.Escape)
            {
                _host.CloseFind();
            }
            else if (e.Key == KeyCode.Enter || e.Key == KeyCode.F3)
            {
                _host.FindNext(shift);
            }
            else if (e.Key == KeyCode.Up)
            {
                _host.FindNext(reverse: true);
            }
            else if (e.Key == KeyCode.Down)
            {
                _host.FindNext();
            }
            else if (e.Key == KeyCode.Backspace)
            {
                _host.RemoveLastFindTextElement();
            }

            return;
        }

        UiElement? focused = _host.FocusManager.FocusedElement;
        if (focused is not UiTextBox && focused is not UiSelectableText)
        {
            if (e.Key == KeyCode.F3)
            {
                _host.OpenFind();
                _host.FindNext(shift);
            }

            return;
        }

        if (focused is UiTextBox { IsNativeTextInputActive: true })
        {
            return;
        }

        string selectedText = focused switch
        {
            UiTextBox box => box.SelectionLength > 0
                ? box.Text.Substring(box.SelectionStart, box.SelectionLength)
                : string.Empty,
            UiSelectableText selectable => selectable.SelectionLength > 0
                ? selectable.Text.Substring(selectable.SelectionStart, selectable.SelectionLength)
                : string.Empty,
            _ => string.Empty
        };

        if (control)
        {
            switch (e.Key)
            {
                case KeyCode.A:
                    if (focused is UiTextBox input)
                    {
                        input.SelectAll();
                    }
                    else if (focused is UiSelectableText selectable)
                    {
                        selectable.SelectAll();
                    }

                    return;
                case KeyCode.C:
                    _clipboardTask = CopyTextAsync(selectedText);
                    return;
                case KeyCode.X when focused is UiTextBox { IsReadOnly: false }:
                    _clipboardTask = CutTextAsync((UiTextBox)focused, selectedText);
                    return;
                case KeyCode.V when focused is UiTextBox { IsReadOnly: false }:
                    _clipboardTask = PasteTextAsync((UiTextBox)focused);
                    return;
            }
        }

        bool rightToLeft = UiSurfaceHost.GetFlowDirection(focused) == FlowDirection.RightToLeft;
        switch (e.Key)
        {
            case KeyCode.Left:
                MoveTextCaret(focused, moveForward: rightToLeft, shift);
                break;
            case KeyCode.Right:
                MoveTextCaret(focused, moveForward: !rightToLeft, shift);
                break;
            case KeyCode.Home:
                MoveTextCaretToBoundary(focused, toEnd: false, shift);
                break;
            case KeyCode.End:
                MoveTextCaretToBoundary(focused, toEnd: true, shift);
                break;
            case KeyCode.Backspace when focused is UiTextBox box:
                box.Delete(backward: true);
                break;
            case KeyCode.Delete when focused is UiTextBox box:
                box.Delete(backward: false);
                break;
        }
    }

    public void HandleTextInput(SurfaceTextInputEvent e)
    {
        if (string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        if (_host.IsFindOpen)
        {
            _host.AppendFindText(e.Text);
            return;
        }

        if (_host.FocusManager.FocusedElement is UiTextBox { IsNativeTextInputActive: false, IsReadOnly: false } textBox &&
            _host.IsAvailableDescendant(textBox))
        {
            textBox.ReplaceSelection(e.Text);
        }
    }

    public void Dispose() => _focusChangedSubscription.Dispose();

    private static void MoveTextCaret(UiElement element, bool moveForward, bool extend)
    {
        if (element is UiTextBox textBox)
        {
            textBox.MoveCaret(moveForward, extend);
        }
        else if (element is UiSelectableText selectable)
        {
            selectable.MoveCaret(moveForward, extend);
        }
    }

    private static void MoveTextCaretToBoundary(UiElement element, bool toEnd, bool extend)
    {
        if (element is UiTextBox textBox)
        {
            textBox.MoveCaretToBoundary(toEnd, extend);
        }
        else if (element is UiSelectableText selectable)
        {
            selectable.SetSelectionFromAnchor(extend
                ? (selectable.SelectionLength == 0 ? selectable.CaretIndex : selectable.AnchorIndex)
                : (toEnd ? selectable.Text.Length : 0), toEnd ? selectable.Text.Length : 0);
        }
    }

    private async Task CopyTextAsync(string text)
    {
        IClipboard? clipboard = _host.Clipboard;
        if (clipboard is null || text.Length == 0)
        {
            _host.LastClipboardOperationSucceeded = false;
            return;
        }

        try
        {
            _host.LastClipboardOperationSucceeded = await clipboard.WriteTextAsync(text);
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            _host.LastClipboardOperationSucceeded = false;
        }
    }

    private async Task CutTextAsync(UiTextBox textBox, string text)
    {
        IClipboard? clipboard = _host.Clipboard;
        if (clipboard is null || text.Length == 0 || textBox.IsReadOnly)
        {
            _host.LastClipboardOperationSucceeded = false;
            return;
        }

        int editVersion = textBox.EditVersion;
        int focusGeneration = _focusGeneration;
        UiElement? focused = _host.FocusManager.FocusedElement;
        try
        {
            bool copied = await clipboard.WriteTextAsync(text);
            _host.LastClipboardOperationSucceeded = copied;
            if (copied && !_host.IsDisposed && ReferenceEquals(_host.FocusManager.FocusedElement, focused) &&
                ReferenceEquals(focused, textBox) && _host.IsAvailableDescendant(textBox) &&
                textBox.EditVersion == editVersion && _focusGeneration == focusGeneration &&
                !textBox.IsNativeTextInputActive)
            {
                textBox.Delete(backward: true);
            }
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            _host.LastClipboardOperationSucceeded = false;
        }
    }

    private async Task PasteTextAsync(UiTextBox textBox)
    {
        IClipboard? clipboard = _host.Clipboard;
        if (clipboard is null || textBox.IsReadOnly || textBox.IsNativeTextInputActive)
        {
            _host.LastClipboardOperationSucceeded = false;
            return;
        }

        int editVersion = textBox.EditVersion;
        int focusGeneration = _focusGeneration;
        int requestVersion = ++_pasteRequestVersion;
        try
        {
            string? text = await clipboard.ReadTextAsync();
            _host.LastClipboardOperationSucceeded = text is not null;
            if (text is not null && !_host.IsDisposed && requestVersion == _pasteRequestVersion &&
                ReferenceEquals(_host.FocusManager.FocusedElement, textBox) &&
                _host.IsAvailableDescendant(textBox) &&
                textBox.EditVersion == editVersion && _focusGeneration == focusGeneration &&
                !textBox.IsReadOnly && !textBox.IsNativeTextInputActive)
            {
                textBox.ReplaceSelection(text);
            }
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            _host.LastClipboardOperationSucceeded = false;
        }
    }

    private static bool IsClipboardFailure(Exception exception) =>
        exception is InvalidOperationException or IOException or UnauthorizedAccessException or
            NotSupportedException or OperationCanceledException or System.Runtime.InteropServices.ExternalException;

    private static UiElement? HitTest(UiElement node, float x, float y)
    {
        if (!node.Visible || !node.Enabled || !node.LayoutRect.Contains(x, y))
        {
            return null;
        }

        List<UiElement> children = node.InternalChildren;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            UiElement? childHit = HitTest(children[i], x, y);
            if (childHit is not null)
            {
                return childHit;
            }
        }

        return node;
    }
}
