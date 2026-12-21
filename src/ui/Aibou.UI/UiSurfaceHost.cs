using Aibou.Drawing;
using Aibou.Platform;
using Aibou.Surfaces;
using R3;

namespace Aibou.UI;

/// <summary>
/// Hosts a retained <see cref="UiElement"/> tree on a <see cref="PixelSurface"/>, executing layout, pointer hit-testing,
/// focus management, and software RGBA8 rendering with dirty-rectangle tracking.
/// </summary>
public sealed class UiSurfaceHost : IDisposable
{
    private const int SelectionRectBufferSize = 64;
    private const int FindBarHeight = 22;
    private static readonly IDrawingTextShaper DefaultTextShaper = new BasicDrawingTextShaper();
    private readonly UiLayoutEngine _layoutEngine = new();
    private readonly List<UiText> _textElements = [];
    private readonly IDisposable _focusChangedSubscription;
    private UiButton? _hoveredButton;
    private UiButton? _pressedButton;
    private UiElement? _dragSelectingText;
    private int _dragAnchor;
    private UiSemanticTree? _semanticTree;
    private IAccessibilityBridge? _accessibilityBridge;
    private PlatformAccessibilityBridge? _ownedPlatformAccessibilityBridge;
    private IDrawingTextShaper _textShaper = DefaultTextShaper;
    private IClipboard? _clipboard;
    private Task _clipboardTask = Task.CompletedTask;
    private UiText? _findMatchElement;
    private int _findMatchStart = -1;
    private string _findQuery = string.Empty;
    private int _pasteRequestVersion;
    private int _focusGeneration;
    private ulong _semanticVersion;
    private bool _isFindOpen;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="UiSurfaceHost"/> owning a <see cref="PixelSurface"/> of the specified dimensions.
    /// </summary>
    /// <param name="surfaceId">Identifier assigned to the owned <see cref="PixelSurface"/>.</param>
    /// <param name="name">Diagnostic name of the owned surface.</param>
    /// <param name="width">Surface width in pixels.</param>
    /// <param name="height">Surface height in pixels.</param>
    /// <param name="root">The root retained UI element.</param>
    public UiSurfaceHost(SurfaceId surfaceId, string name, int width, int height, UiElement root)
    {
        ArgumentNullException.ThrowIfNull(root);

        Root = root;
        Surface = new PixelSurface(surfaceId, name, width, height);
        FocusManager = new UiFocusManager();
        FocusManager.SetRoot(root);
        _focusChangedSubscription = FocusManager.FocusChanged.Subscribe(_ => _focusGeneration++);
        Surface.PointerEventHandler = HandlePointerEvent;
        Surface.KeyEventHandler = HandleKeyEvent;
        Surface.TextInputHandler = HandleTextInput;
    }

    /// <summary>Gets the owned RGBA8 <see cref="PixelSurface"/>.</summary>
    public PixelSurface Surface { get; }

    /// <summary>Gets the root <see cref="UiElement"/> of the hosted UI tree.</summary>
    public UiElement Root { get; }

    /// <summary>Gets the <see cref="UiFocusManager"/> governing keyboard and gamepad focus for this surface.</summary>
    public UiFocusManager FocusManager { get; }

    /// <summary>Gets or sets the asynchronous clipboard used by text copy, cut, and paste commands.</summary>
    public IClipboard? Clipboard
    {
        get => _clipboard;
        set => _clipboard = value;
    }

    /// <summary>Gets whether the most recent clipboard request succeeded.</summary>
    public bool LastClipboardOperationSucceeded { get; private set; }

    /// <summary>Gets or sets the shaper used to retain proportional text geometry for hit-testing and selection.</summary>
    public IDrawingTextShaper TextShaper
    {
        get => _textShaper;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!ReferenceEquals(_textShaper, value))
            {
                _textShaper = value;
                Root.MarkVisualDirty();
                Root.MarkSemanticsDirty();
            }
        }
    }

    /// <summary>Gets whether the in-surface find bar is open.</summary>
    public bool IsFindOpen => _isFindOpen;

    /// <summary>Gets the current in-surface find query.</summary>
    public string FindQuery => _findQuery;

    /// <summary>Gets the start index of the current text match, or -1 when there is no match.</summary>
    public int FindMatchStart => _findMatchStart;

    /// <summary>Opens the in-surface find bar and clears its previous query.</summary>
    public void OpenFind()
    {
        if (_isFindOpen)
        {
            return;
        }

        _isFindOpen = true;
        _findQuery = string.Empty;
        _findMatchElement = null;
        _findMatchStart = -1;
        Root.MarkVisualDirty();
    }

    /// <summary>Closes the in-surface find bar and clears its active highlight.</summary>
    public void CloseFind()
    {
        if (!_isFindOpen)
        {
            return;
        }

        _isFindOpen = false;
        _findQuery = string.Empty;
        _findMatchElement = null;
        _findMatchStart = -1;
        Root.MarkVisualDirty();
    }

    /// <summary>Moves the find highlight to the next or previous matching text range.</summary>
    /// <param name="reverse">Moves to the previous match when <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when a match was found.</returns>
    public bool FindNext(bool reverse = false)
    {
        if (string.IsNullOrEmpty(_findQuery))
        {
            _findMatchElement = null;
            _findMatchStart = -1;
            Root.MarkVisualDirty();
            return false;
        }

        _textElements.Clear();
        CollectTextElements(Root, _textElements);
        if (_textElements.Count == 0)
        {
            _findMatchElement = null;
            _findMatchStart = -1;
            return false;
        }

        int currentElementIndex = _findMatchElement is null ? -1 : _textElements.IndexOf(_findMatchElement);
        int count = _textElements.Count;
        int startOffset = currentElementIndex < 0
            ? (reverse ? count - 1 : 0)
            : currentElementIndex;
        int searchSteps = count + (currentElementIndex >= 0 ? 1 : 0);
        for (int step = 0; step < searchSteps; step++)
        {
            int elementIndex = (startOffset + (reverse ? -step : step) + count) % count;
            UiText element = _textElements[elementIndex];
            int from = reverse ? element.Text.Length - _findQuery.Length : 0;
            if (ReferenceEquals(element, _findMatchElement))
            {
                from = step == 0
                    ? (reverse ? _findMatchStart - 1 : _findMatchStart + _findQuery.Length)
                    : (reverse ? element.Text.Length - _findQuery.Length : 0);
            }

            int found = reverse
                ? (from < 0 ? -1 : element.Text.LastIndexOf(_findQuery, from, StringComparison.OrdinalIgnoreCase))
                : element.Text.IndexOf(_findQuery, Math.Clamp(from, 0, element.Text.Length), StringComparison.OrdinalIgnoreCase);
            if (found >= 0)
            {
                _findMatchElement = element;
                _findMatchStart = found;
                Root.MarkVisualDirty();
                return true;
            }
        }

        _findMatchElement = null;
        _findMatchStart = -1;
        Root.MarkVisualDirty();
        return false;
    }

    internal static AccessibilityRect GetTextInputCaretBounds(UiTextBox textBox) =>
        textBox.GetCaretBounds(GetFlowDirection(textBox) == FlowDirection.RightToLeft);

    /// <summary>Gets the latest immutable accessibility tree, updating layout and semantics when needed.</summary>
    public UiSemanticTree Semantics
    {
        get
        {
            if (_layoutEngine.Layout(Root, Surface.Width, Surface.Height))
            {
                Root.MarkSemanticsDirty();
            }

            PrepareTextGeometry(Root);
            UpdateSemantics();
            return _semanticTree!;
        }
    }

    /// <summary>Gets or sets the optional bridge notified when the accessibility tree changes.</summary>
    public IAccessibilityBridge? AccessibilityBridge
    {
        get => _accessibilityBridge;
        set
        {
            if (ReferenceEquals(_accessibilityBridge, value))
            {
                return;
            }

            _ownedPlatformAccessibilityBridge?.Dispose();
            _ownedPlatformAccessibilityBridge = null;
            _accessibilityBridge = null;
            UiSemanticTree tree = Semantics;
            _accessibilityBridge = value;
            if (value is not null)
            {
                value.UpdateTree(tree);
            }
        }
    }

    /// <summary>Connects an optional platform-native accessibility transport to this host.</summary>
    /// <param name="transport">The platform-neutral transport capability.</param>
    /// <returns>The bridge adapting this UI host to the transport.</returns>
    public PlatformAccessibilityBridge ConnectAccessibilityTransport(IPlatformAccessibilityTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _ownedPlatformAccessibilityBridge?.Dispose();
        _ownedPlatformAccessibilityBridge = null;
        _accessibilityBridge = null;
        UiSemanticTree tree = Semantics;
        var bridge = new PlatformAccessibilityBridge(this, transport);
        _accessibilityBridge = bridge;
        _ownedPlatformAccessibilityBridge = bridge;
        bridge.UpdateTree(tree);
        return bridge;
    }

    /// <summary>Gets or sets the surface clear color applied before rendering dirty frames.</summary>
    public UiColor ClearColor { get; set; } = UiColor.Transparent;

    /// <summary>
    /// Runs layout and renders the UI tree into <see cref="Surface"/> if layout or visuals are dirty.
    /// </summary>
    /// <returns><see langword="true"/> if pixels were re-rendered; <see langword="false"/> if the UI tree was clean.</returns>
    public bool UpdateAndRender()
    {
        bool layoutChanged = _layoutEngine.Layout(Root, Surface.Width, Surface.Height);
        if (layoutChanged)
        {
            Root.MarkSemanticsDirty();
        }

        PrepareTextGeometry(Root);
        UpdateSemantics();
        if (!layoutChanged && !Root.IsVisualDirty)
        {
            return false;
        }

        Span<byte> pixels = Surface.WriteRgba8Pixels();
        ClearBuffer(pixels, ClearColor);
        RenderNode(pixels, Surface.Width, Surface.Height, Root);
        if (_isFindOpen)
        {
            RenderFindBar(pixels, Surface.Width, Surface.Height);
        }
        ClearVisualDirtyRecursive(Root);
        Surface.MarkDirty(new SurfaceDirtyRect(0, 0, Surface.Width, Surface.Height));
        return true;
    }

    /// <summary>
    /// Performs an action advertised by an element in the current accessibility tree.
    /// </summary>
    /// <param name="element">The retained element targeted by the action.</param>
    /// <param name="action">The single accessibility action to perform.</param>
    /// <param name="value">The value supplied for <see cref="UiAccessibilityAction.SetValue"/>.</param>
    /// <returns><see langword="true"/> if the action was supported and performed; otherwise <see langword="false"/>.</returns>
    public bool PerformAccessibilityAction(UiElement element, UiAccessibilityAction action, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!IsAvailableDescendant(element) || (GetSupportedActions(element, isEnabled: true) & action) != action)
        {
            return false;
        }

        return action switch
        {
            UiAccessibilityAction.Invoke when element is UiButton button => Invoke(button),
            UiAccessibilityAction.Focus when element.Focusable => Focus(element),
            UiAccessibilityAction.SetValue => SetValue(element, value),
            _ => false
        };
    }

    /// <summary>
    /// Disposes managed resources owned by this host.
    /// </summary>
    public void Dispose()
    {
        Surface.PointerEventHandler = null;
        Surface.KeyEventHandler = null;
        Surface.TextInputHandler = null;
        _disposed = true;
        _ownedPlatformAccessibilityBridge?.Dispose();
        _ownedPlatformAccessibilityBridge = null;
        _accessibilityBridge = null;
        _focusChangedSubscription.Dispose();
        FocusManager.Dispose();
    }

    private void HandlePointerEvent(SurfacePointerEvent e)
    {
        UiElement? hit = HitTest(Root, e.LocalX, e.LocalY);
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
                FocusManager.SetFocus(_pressedButton);
            }
            else if (hit is UiTextBox or UiSelectableText)
            {
                if (hit.Focusable)
                {
                    FocusManager.SetFocus(hit);
                }

                if (hit.Enabled)
                {
                    int index = GetTextIndexAt((UiText)hit, e.LocalX, e.LocalY);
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
                FocusManager.SetFocus(hit);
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
                if (IsAvailableDescendant(pressed) && pressed.LayoutRect.Contains(e.LocalX, e.LocalY))
                {
                    pressed.Click();
                }
            }
        }
        else if (e.Kind == SurfacePointerEventKind.Move && _dragSelectingText is not null)
        {
            if (!IsAvailableDescendant(_dragSelectingText))
            {
                _dragSelectingText = null;
                return;
            }

            int index = GetTextIndexAt((UiText)_dragSelectingText, e.LocalX, e.LocalY);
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

    private SurfaceKeyModifiers CurrentModifiers { get; set; }

    private void HandleKeyEvent(SurfaceKeyEvent e)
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
            OpenFind();
            return;
        }

        if (_isFindOpen)
        {
            if (e.Key == KeyCode.Escape)
            {
                CloseFind();
            }
            else if (e.Key == KeyCode.Enter || e.Key == KeyCode.F3)
            {
                FindNext(shift);
            }
            else if (e.Key == KeyCode.Up)
            {
                FindNext(reverse: true);
            }
            else if (e.Key == KeyCode.Down)
            {
                FindNext();
            }
            else if (e.Key == KeyCode.Backspace)
            {
                RemoveLastFindTextElement();
            }

            return;
        }

        UiElement? focused = FocusManager.FocusedElement;
        if (focused is not UiTextBox && focused is not UiSelectableText)
        {
            if (e.Key == KeyCode.F3)
            {
                _isFindOpen = true;
                FindNext(shift);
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

        bool rightToLeft = GetFlowDirection(focused) == FlowDirection.RightToLeft;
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

    private void HandleTextInput(SurfaceTextInputEvent e)
    {
        if (string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        if (_isFindOpen)
        {
            _findQuery += e.Text.Replace("\r", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal);
            _findMatchElement = null;
            _findMatchStart = -1;
            FindNext();
            Root.MarkVisualDirty();
            return;
        }

        if (FocusManager.FocusedElement is UiTextBox { IsNativeTextInputActive: false, IsReadOnly: false } textBox &&
            IsAvailableDescendant(textBox))
        {
            textBox.ReplaceSelection(e.Text);
        }
    }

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

    private void RemoveLastFindTextElement()
    {
        if (_findQuery.Length == 0)
        {
            return;
        }

        int previous = 0;
        int cursor = 0;
        while (cursor < _findQuery.Length)
        {
            previous = cursor;
            cursor += System.Globalization.StringInfo.GetNextTextElementLength(_findQuery, cursor);
        }

        _findQuery = _findQuery[..previous];
        _findMatchElement = null;
        _findMatchStart = -1;
        FindNext();
    }

    private async Task CopyTextAsync(string text)
    {
        IClipboard? clipboard = _clipboard;
        if (clipboard is null || text.Length == 0)
        {
            LastClipboardOperationSucceeded = false;
            return;
        }

        try
        {
            LastClipboardOperationSucceeded = await clipboard.WriteTextAsync(text);
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            LastClipboardOperationSucceeded = false;
        }
    }

    private async Task CutTextAsync(UiTextBox textBox, string text)
    {
        IClipboard? clipboard = _clipboard;
        if (clipboard is null || text.Length == 0 || textBox.IsReadOnly)
        {
            LastClipboardOperationSucceeded = false;
            return;
        }

        int editVersion = textBox.EditVersion;
        int focusGeneration = _focusGeneration;
        UiElement? focused = FocusManager.FocusedElement;
        try
        {
            bool copied = await clipboard.WriteTextAsync(text);
            LastClipboardOperationSucceeded = copied;
            if (copied && !_disposed && ReferenceEquals(FocusManager.FocusedElement, focused) &&
                ReferenceEquals(focused, textBox) && IsAvailableDescendant(textBox) &&
                textBox.EditVersion == editVersion && _focusGeneration == focusGeneration &&
                !textBox.IsNativeTextInputActive)
            {
                textBox.Delete(backward: true);
            }
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            LastClipboardOperationSucceeded = false;
        }
    }

    private async Task PasteTextAsync(UiTextBox textBox)
    {
        IClipboard? clipboard = _clipboard;
        if (clipboard is null || textBox.IsReadOnly || textBox.IsNativeTextInputActive)
        {
            LastClipboardOperationSucceeded = false;
            return;
        }

        int editVersion = textBox.EditVersion;
        int focusGeneration = _focusGeneration;
        int requestVersion = ++_pasteRequestVersion;
        try
        {
            string? text = await clipboard.ReadTextAsync();
            LastClipboardOperationSucceeded = text is not null;
            if (text is not null && !_disposed && requestVersion == _pasteRequestVersion &&
                ReferenceEquals(FocusManager.FocusedElement, textBox) && IsAvailableDescendant(textBox) &&
                textBox.EditVersion == editVersion && _focusGeneration == focusGeneration &&
                !textBox.IsReadOnly && !textBox.IsNativeTextInputActive)
            {
                textBox.ReplaceSelection(text);
            }
        }
        catch (Exception exception) when (IsClipboardFailure(exception))
        {
            LastClipboardOperationSucceeded = false;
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

    private void RenderNode(Span<byte> pixels, int width, int height, UiElement node)
    {
        if (!node.Visible || node.LayoutRect.IsEmpty)
        {
            return;
        }

        UiRect rect = node.LayoutRect;
        int rx = (int)MathF.Floor(rect.X);
        int ry = (int)MathF.Floor(rect.Y);
        int rw = (int)MathF.Ceiling(rect.Width);
        int rh = (int)MathF.Ceiling(rect.Height);

        switch (node)
        {
            case UiPanel panel:
                if (panel.BackgroundColor.A > 0)
                {
                    FillRect(pixels, width, height, rx, ry, rw, rh, panel.BackgroundColor);
                }

                int border = (int)MathF.Round(panel.BorderWidth);
                if (border > 0 && panel.BorderColor.A > 0)
                {
                    DrawBorder(pixels, width, height, rx, ry, rw, rh, border, panel.BorderColor);
                }

                break;

            case UiButton button:
                UiColor bg = button.IsPressed
                    ? button.PressedColor
                    : button.IsHovered
                        ? button.HoverColor
                        : button.IsFocused
                            ? button.FocusedColor
                            : button.BackgroundColor;

                if (bg.A > 0)
                {
                    FillRect(pixels, width, height, rx, ry, rw, rh, bg);
                }

                if (!string.IsNullOrEmpty(button.Label))
                {
                    float textWidth = UiBitmapFont.MeasureWidth(button.Label, button.FontScale);
                    float textHeight = UiBitmapFont.MeasureHeight(button.FontScale);
                    int tx = (int)MathF.Floor(rect.X + ((rect.Width - textWidth) * 0.5f));
                    int ty = (int)MathF.Floor(rect.Y + ((rect.Height - textHeight) * 0.5f));
                    UiBitmapFont.DrawText(pixels, width, height, tx, ty, button.Label, button.TextColor, button.FontScale);
                }

                break;

            case UiText text:
                RenderText(pixels, width, height, text);
                break;
        }

        if (node.IsFocused && node.FocusRingWidth > 0f)
        {
            int ringWidth = Math.Max(1, (int)MathF.Round(node.FocusRingWidth));
            DrawBorder(pixels, width, height, rx, ry, rw, rh, ringWidth, node.FocusRingColor);
        }

        List<UiElement> children = node.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            RenderNode(pixels, width, height, children[i]);
        }
    }

    private void RenderText(Span<byte> pixels, int width, int height, UiText text)
    {
        UiRect rect = text.LayoutRect;
        bool rightToLeft = GetFlowDirection(text) == FlowDirection.RightToLeft;
        DrawingGlyphRun? glyphRun = rightToLeft ? null : text.GetGlyphRun(_textShaper);
        int textWidth = (int)MathF.Ceiling(UiBitmapFont.MeasureWidth(text.Text, text.FontScale));
        int tx = (int)MathF.Floor(glyphRun is not null
            ? rect.X + text.Padding.Left
            : rightToLeft
                ? rect.Right - text.Padding.Right - textWidth
                : rect.X + text.Padding.Left);
        int ty = (int)MathF.Floor(rect.Y + text.Padding.Top);
        int geometryY = glyphRun is null ? ty : ty + GetBaselineOffset(text);

        int selectionStart = 0;
        int selectionLength = 0;
        UiColor selectionColor = UiColor.Blue;
        UiColor selectedTextColor = UiColor.White;
        if (text is UiTextBox textBox)
        {
            selectionStart = textBox.SelectionStart;
            selectionLength = textBox.SelectionLength;
        }
        else if (text is UiSelectableText selectable)
        {
            selectionStart = selectable.SelectionStart;
            selectionLength = selectable.SelectionLength;
            selectionColor = selectable.SelectionColor;
            selectedTextColor = selectable.SelectionTextColor;
        }

        if (selectionLength > 0)
        {
            DrawTextRange(pixels, width, height, text, glyphRun, tx, geometryY,
                selectionStart, selectionLength, selectionColor);
        }

        if (ReferenceEquals(text, _findMatchElement) &&
            (_findMatchStart < 0 || _findMatchStart + _findQuery.Length > text.Text.Length ||
             string.Compare(text.Text, _findMatchStart, _findQuery, 0, _findQuery.Length,
                 StringComparison.OrdinalIgnoreCase) != 0))
        {
            _findMatchElement = null;
            _findMatchStart = -1;
            _ = FindNext();
        }

        bool hasFindMatch = ReferenceEquals(text, _findMatchElement) &&
            _findMatchStart >= 0 && _findMatchStart + _findQuery.Length <= text.Text.Length;
        if (hasFindMatch)
        {
            DrawTextRange(pixels, width, height, text, glyphRun, tx, geometryY,
                _findMatchStart, _findQuery.Length, UiColor.Yellow);
        }

        if (!string.IsNullOrEmpty(text.Text))
        {
            UiBitmapFont.DrawText(pixels, width, height, tx, ty, text.Text, text.TextColor, text.FontScale);

            if (selectionLength > 0)
            {
                string selected = text.Text.Substring(selectionStart, selectionLength);
                int selectedX = GetFallbackCaretX(text, tx, selectionStart, rightToLeft);
                UiBitmapFont.DrawText(pixels, width, height, selectedX, ty, selected, selectedTextColor, text.FontScale);
            }
        }

        if (text is UiTextBox input)
        {
            DrawComposition(pixels, width, height, input, glyphRun, tx, ty, geometryY, rightToLeft);
            if (input.IsFocused && input.SelectionLength == 0)
            {
                DrawTextCaret(pixels, width, height, input, glyphRun, tx, geometryY, rightToLeft);
            }
        }
        else if (text is UiSelectableText selectableText && selectableText.IsFocused &&
            selectableText.SelectionLength == 0)
        {
            DrawTextCaret(pixels, width, height, selectableText, glyphRun, tx, geometryY, rightToLeft);
        }
    }

    private static void DrawComposition(
        Span<byte> pixels,
        int width,
        int height,
        UiTextBox textBox,
        DrawingGlyphRun? glyphRun,
        int textX,
        int textY,
        int geometryY,
        bool rightToLeft)
    {
        if (textBox.CompositionLength > 0)
        {
            DrawTextUnderline(pixels, width, height, textBox, glyphRun, textX, geometryY, rightToLeft,
                textBox.CompositionStart, textBox.CompositionLength);
        }

        if (textBox.CompositionText.Length == 0)
        {
            return;
        }

        int index = Math.Clamp(textBox.CompositionStart, 0, textBox.Text.Length);
        int compositionX = GetCaretX(textBox, glyphRun, textX, index, rightToLeft);
        UiBitmapFont.DrawText(pixels, width, height, compositionX, textY,
            textBox.CompositionText, textBox.TextColor, textBox.FontScale);
        if (textBox.CompositionLength == 0)
        {
            int widthPx = (int)MathF.Ceiling(UiBitmapFont.MeasureWidth(textBox.CompositionText, textBox.FontScale));
            int underlineX = rightToLeft ? compositionX - widthPx : compositionX;
            FillRect(pixels, width, height, underlineX, textY + (int)UiBitmapFont.MeasureHeight(textBox.FontScale) - 1,
                Math.Max(1, widthPx), 1, UiColor.Yellow);
        }
    }

    private static void DrawTextRange(
        Span<byte> pixels,
        int width,
        int height,
        UiText text,
        DrawingGlyphRun? glyphRun,
        int textX,
        int textY,
        int start,
        int length,
        UiColor color)
    {
        if (glyphRun is not null)
        {
            Span<DrawingRect> rects = stackalloc DrawingRect[SelectionRectBufferSize];
            int rectCount = glyphRun.GetSelectionRects(start, length, rects);
            for (int i = 0; i < Math.Min(rectCount, rects.Length); i++)
            {
                DrawingRect range = rects[i];
                FillRect(pixels, width, height,
                    textX + (int)MathF.Floor(range.X),
                    textY + (int)MathF.Floor(range.Y),
                    Math.Max(1, (int)MathF.Ceiling(range.Width)),
                    Math.Max(1, (int)MathF.Ceiling(range.Height)),
                    color);
            }

            if (rectCount > 0)
            {
                return;
            }
        }

        bool rtl = GetFlowDirection(text) == FlowDirection.RightToLeft;
        float advance = UiBitmapFont.AdvanceX * Math.Max(1, text.FontScale);
        float x = rtl
            ? text.LayoutRect.Right - text.Padding.Right - (start + length) * advance
            : text.LayoutRect.X + text.Padding.Left + start * advance;
        FillRect(pixels, width, height,
            (int)MathF.Floor(x),
            textY,
            Math.Max(1, (int)MathF.Ceiling(length * advance)),
            (int)UiBitmapFont.MeasureHeight(text.FontScale),
            color);
    }

    private static void DrawTextUnderline(
        Span<byte> pixels,
        int width,
        int height,
        UiText text,
        DrawingGlyphRun? glyphRun,
        int textX,
        int textY,
        bool rightToLeft,
        int start,
        int length)
    {
        if (glyphRun is not null)
        {
            Span<DrawingRect> rects = stackalloc DrawingRect[SelectionRectBufferSize];
            int rectCount = glyphRun.GetSelectionRects(start, length, rects);
            for (int i = 0; i < Math.Min(rectCount, rects.Length); i++)
            {
                DrawingRect range = rects[i];
                int x = textX + (int)MathF.Floor(range.X);
                int underlineY = textY + (int)MathF.Ceiling(range.Y + range.Height) - 1;
                FillRect(pixels, width, height, x, underlineY,
                    Math.Max(1, (int)MathF.Ceiling(range.Width)), 1, UiColor.Yellow);
            }

            if (rectCount > 0)
            {
                return;
            }
        }

        int left = GetFallbackCaretX(text, textX, start, rightToLeft);
        int right = GetFallbackCaretX(text, textX, start + length, rightToLeft);
        int x0 = Math.Min(left, right);
        FillRect(pixels, width, height, x0, textY + (int)UiBitmapFont.MeasureHeight(text.FontScale) - 1,
            Math.Max(1, Math.Abs(right - left)), 1, UiColor.Yellow);
    }

    private static void DrawTextCaret(
        Span<byte> pixels,
        int width,
        int height,
        UiText text,
        DrawingGlyphRun? glyphRun,
        int textX,
        int textY,
        bool rightToLeft)
    {
        int caretX;
        int caretY = textY;
        int caretHeight = (int)UiBitmapFont.MeasureHeight(text.FontScale);
        int caretIndex = text switch
        {
            UiTextBox textBox => textBox.CaretIndex,
            UiSelectableText selectable => selectable.CaretIndex,
            _ => 0
        };
        if (glyphRun is not null)
        {
            DrawingRect caret = glyphRun.GetCaretBounds(caretIndex);
            caretX = textX + (int)MathF.Round(caret.X);
            caretY += (int)MathF.Floor(caret.Y);
            caretHeight = Math.Max(1, (int)MathF.Ceiling(caret.Height));
        }
        else
        {
            caretX = GetFallbackCaretX(text, textX, caretIndex, rightToLeft);
        }

        FillRect(pixels, width, height, caretX, caretY, 1, caretHeight, text.TextColor);
    }

    private static int GetCaretX(UiText text, DrawingGlyphRun? glyphRun, int textX, int index, bool rightToLeft)
    {
        if (glyphRun is not null)
        {
            return textX + (int)MathF.Round(glyphRun.GetCaretBounds(index).X);
        }

        return GetFallbackCaretX(text, textX, index, rightToLeft);
    }

    private static int GetBaselineOffset(UiText text) =>
        (int)MathF.Ceiling(text.FontFace.Ascent * text.FontSize / text.FontFace.UnitsPerEm);

    private static int GetFallbackCaretX(UiText text, int textX, int index, bool rightToLeft)
    {
        int clamped = Math.Clamp(index, 0, text.Text.Length);
        int advance = UiBitmapFont.AdvanceX * Math.Max(1, text.FontScale);
        return rightToLeft
            ? textX + (int)MathF.Round(UiBitmapFont.MeasureWidth(text.Text, text.FontScale)) - clamped * advance
            : textX + clamped * advance;
    }

    private int GetTextIndexAt(UiText text, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y))
        {
            return text switch
            {
                UiTextBox textBox => textBox.CaretIndex,
                UiSelectableText selectable => selectable.CaretIndex,
                _ => 0
            };
        }

        DrawingGlyphRun? run = GetFlowDirection(text) == FlowDirection.RightToLeft
            ? null
            : text.GetGlyphRun(_textShaper);
        float localX = x - text.LayoutRect.X - text.Padding.Left;
        float localY = y - text.LayoutRect.Y - text.Padding.Top;
        int index;
        if (run is not null)
        {
            index = run.CharIndexAt(new System.Numerics.Vector2(localX, localY));
        }
        else
        {
            int advance = UiBitmapFont.AdvanceX * Math.Max(1, text.FontScale);
            float distance = localX;
            if (GetFlowDirection(text) == FlowDirection.RightToLeft)
            {
                distance = text.LayoutRect.Width - text.Padding.Right - text.Padding.Left - localX;
            }

            index = (int)MathF.Round(distance / Math.Max(1, advance));
        }

        return NormalizeGraphemeBoundary(text.Text, Math.Clamp(index, 0, text.Text.Length));
    }

    private static int NormalizeGraphemeBoundary(string text, int index)
    {
        if (index <= 0 || index >= text.Length)
        {
            return index;
        }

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
                return index - cursor < next - index ? cursor : next;
            }

            cursor = next;
        }

        return text.Length;
    }

    private static FlowDirection GetFlowDirection(UiElement element)
    {
        UiElement? current = element;
        while (current is not null)
        {
            if (current.FlowDirection != FlowDirection.Inherit)
            {
                return current.FlowDirection;
            }

            current = current.Parent;
        }

        return FlowDirection.LeftToRight;
    }

    private void PrepareTextGeometry(UiElement element)
    {
        if (element is UiText text)
        {
            text.GetGlyphRun(_textShaper);
        }

        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            PrepareTextGeometry(children[i]);
        }
    }

    private static void CollectTextElements(UiElement element, List<UiText> result)
    {
        if (element is UiText text && element.Visible)
        {
            result.Add(text);
        }

        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            CollectTextElements(children[i], result);
        }
    }

    private void RenderFindBar(Span<byte> pixels, int width, int height)
    {
        int barHeight = Math.Min(FindBarHeight, height);
        FillRect(pixels, width, height, 0, height - barHeight, width, barHeight, UiColor.DarkGray);
        DrawBorder(pixels, width, height, 0, height - barHeight, width, barHeight, 1, UiColor.LightGray);
        string label = string.Concat("Find: ", _findQuery, "   Enter/Shift+Enter: Next/Previous   Esc: Close");
        UiBitmapFont.DrawText(pixels, width, height, 4, height - barHeight + 7, label, UiColor.White, 1);
    }

    private static void ClearVisualDirtyRecursive(UiElement node)
    {
        node.ClearVisualDirty();
        List<UiElement> children = node.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            ClearVisualDirtyRecursive(children[i]);
        }
    }

    private void UpdateSemantics()
    {
        if (!Root.IsSemanticsDirty && _semanticTree is not null)
        {
            return;
        }

        FocusManager.ReconcileFocus(Root);
        UiSemanticsNode? rootNode = Root.Visible
            ? BuildSemanticNode(Root, inheritedEnabled: true, FlowDirection.LeftToRight)
            : null;
        _semanticTree = new UiSemanticTree(++_semanticVersion, rootNode);
        ClearSemanticsDirtyRecursive(Root);
        _accessibilityBridge?.UpdateTree(_semanticTree);
    }

    private static UiSemanticsNode BuildSemanticNode(
        UiElement element,
        bool inheritedEnabled,
        FlowDirection inheritedFlowDirection)
    {
        FlowDirection resolvedFlowDirection = element.FlowDirection == FlowDirection.Inherit
            ? inheritedFlowDirection
            : element.FlowDirection;
        List<UiElement> elements = element.InternalChildren;
        List<UiSemanticsNode>? childNodes = null;
        for (int i = 0; i < elements.Count; i++)
        {
            UiElement child = elements[i];
            if (!child.Visible)
            {
                continue;
            }

            childNodes ??= new List<UiSemanticsNode>(elements.Count);
            childNodes.Add(BuildSemanticNode(child, inheritedEnabled && element.Enabled, resolvedFlowDirection));
        }

        bool isEnabled = inheritedEnabled && element.Enabled;
        UiAccessibilityState states = element.AccessibleStates;
        if (!isEnabled)
        {
            states |= UiAccessibilityState.Disabled;
        }

        if (element.IsFocused)
        {
            states |= UiAccessibilityState.Focused;
        }

        if (element is UiButton { IsHovered: true })
        {
            states |= UiAccessibilityState.Hovered;
        }

        if (element is UiButton { IsPressed: true })
        {
            states |= UiAccessibilityState.Pressed;
        }

        UiAccessibilityAction actions = GetSupportedActions(element, isEnabled);

        string label = element.AccessibleLabel;
        if (label.Length == 0)
        {
            label = element switch
            {
                UiButton button => button.Label,
                UiText text => text.Text,
                _ => element.Name
            };
        }

        return new UiSemanticsNode(
            element,
            element.Id,
            element.AccessibleRole,
            label,
            element.AccessibleValue,
            states,
            actions,
            element.LayoutRect,
            resolvedFlowDirection,
            element.HeadingLevel,
            element.LivePoliteness,
            childNodes?.ToArray() ?? Array.Empty<UiSemanticsNode>());
    }

    private static UiAccessibilityAction GetSupportedActions(UiElement element, bool isEnabled)
    {
        if (!isEnabled)
        {
            return UiAccessibilityAction.None;
        }

        UiAccessibilityAction actions = element.AccessibleActions;
        if (element.Focusable)
        {
            actions |= UiAccessibilityAction.Focus;
        }
        else
        {
            actions &= ~UiAccessibilityAction.Focus;
        }

        if (element is not UiButton)
        {
            actions &= ~UiAccessibilityAction.Invoke;
        }

        if ((element.AccessibleStates & UiAccessibilityState.ReadOnly) != 0)
        {
            actions &= ~UiAccessibilityAction.SetValue;
        }

        return actions;
    }

    private static void ClearSemanticsDirtyRecursive(UiElement element)
    {
        element.ClearSemanticsDirty();
        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            ClearSemanticsDirtyRecursive(children[i]);
        }
    }

    private bool IsAvailableDescendant(UiElement element)
    {
        UiElement? current = element;
        while (current is not null && current.Visible && current.Enabled)
        {
            if (ReferenceEquals(current, Root))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    private static bool Invoke(UiButton button)
    {
        button.Click();
        return true;
    }

    private bool Focus(UiElement element)
    {
        FocusManager.SetFocus(element);
        return ReferenceEquals(FocusManager.FocusedElement, element);
    }

    private static bool SetValue(UiElement element, string? value)
    {
        if (element is UiTextBox textBox)
        {
            textBox.Text = value ?? string.Empty;
            return true;
        }

        element.AccessibleValue = value ?? string.Empty;
        return true;
    }

    private static void ClearBuffer(Span<byte> pixels, UiColor color)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.R;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.B;
            pixels[i + 3] = color.A;
        }
    }

    private static void FillRect(
        Span<byte> pixels,
        int surfaceWidth,
        int surfaceHeight,
        int x,
        int y,
        int width,
        int height,
        UiColor color)
    {
        int x0 = Math.Clamp(x, 0, surfaceWidth);
        int y0 = Math.Clamp(y, 0, surfaceHeight);
        int x1 = Math.Clamp(x + width, 0, surfaceWidth);
        int y1 = Math.Clamp(y + height, 0, surfaceHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        int stride = surfaceWidth * 4;
        for (int py = y0; py < y1; py++)
        {
            int rowOffset = py * stride;
            for (int px = x0; px < x1; px++)
            {
                int idx = rowOffset + (px * 4);
                pixels[idx] = color.R;
                pixels[idx + 1] = color.G;
                pixels[idx + 2] = color.B;
                pixels[idx + 3] = color.A;
            }
        }
    }

    private static void DrawBorder(
        Span<byte> pixels,
        int surfaceWidth,
        int surfaceHeight,
        int x,
        int y,
        int width,
        int height,
        int thickness,
        UiColor color)
    {
        FillRect(pixels, surfaceWidth, surfaceHeight, x, y, width, thickness, color);
        FillRect(pixels, surfaceWidth, surfaceHeight, x, y + height - thickness, width, thickness, color);
        FillRect(pixels, surfaceWidth, surfaceHeight, x, y, thickness, height, color);
        FillRect(pixels, surfaceWidth, surfaceHeight, x + width - thickness, y, thickness, height, color);
    }
}
