using Aibou.Drawing;
using Aibou.Platform;
using Aibou.Surfaces;

namespace Aibou.UI;

/// <summary>
/// Hosts a retained <see cref="UiElement"/> tree on a <see cref="PixelSurface"/>, executing layout, pointer hit-testing,
/// focus management, and software RGBA8 rendering with dirty-rectangle tracking.
/// </summary>
public sealed class UiSurfaceHost : IDisposable
{
    private const int FindBarHeight = 22;
    private static readonly IDrawingTextShaper DefaultTextShaper = new BasicDrawingTextShaper();
    private readonly UiLayoutEngine _layoutEngine = new();
    private readonly UiTextRenderer _textRenderer = new();
    private readonly UiFindController _findController;
    private readonly UiTextInputController _textInputController;
    private UiSemanticTree? _semanticTree;
    private IAccessibilityBridge? _accessibilityBridge;
    private PlatformAccessibilityBridge? _ownedPlatformAccessibilityBridge;
    private IDrawingTextShaper _textShaper = DefaultTextShaper;
    private IClipboard? _clipboard;
    private ulong _semanticVersion;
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
        _findController = new UiFindController(root);
        Surface = new PixelSurface(surfaceId, name, width, height);
        FocusManager = new UiFocusManager();
        _textInputController = new UiTextInputController(this);
        FocusManager.SetRoot(root);
        Surface.PointerEventHandler = _textInputController.HandlePointerEvent;
        Surface.KeyEventHandler = _textInputController.HandleKeyEvent;
        Surface.TextInputHandler = _textInputController.HandleTextInput;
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
    public bool LastClipboardOperationSucceeded { get; internal set; }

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

    /// <summary>Gets or sets the rasterizer used to draw retained shaped glyph runs.</summary>
    public IUiGlyphRunRasterizer GlyphRunRasterizer
    {
        get => _textRenderer.Rasterizer;
        set
        {
            _textRenderer.Rasterizer = value;
            Root.MarkVisualDirty();
        }
    }

    /// <summary>Gets whether the in-surface find bar is open.</summary>
    public bool IsFindOpen => _findController.IsOpen;

    /// <summary>Gets the current in-surface find query.</summary>
    public string FindQuery => _findController.Query;

    /// <summary>Gets the start index of the current text match, or -1 when there is no match.</summary>
    public int FindMatchStart => _findController.MatchStart;

    /// <summary>Opens the in-surface find bar and clears its previous query.</summary>
    public void OpenFind()
    {
        _findController.Open();
    }

    /// <summary>Closes the in-surface find bar and clears its active highlight.</summary>
    public void CloseFind()
    {
        _findController.Close();
    }

    /// <summary>Moves the find highlight to the next or previous matching text range.</summary>
    /// <param name="reverse">Moves to the previous match when <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when a match was found.</returns>
    public bool FindNext(bool reverse = false)
    {
        return _findController.FindNext(reverse);
    }

    internal bool IsDisposed => _disposed;

    internal void AppendFindText(string text) => _findController.Append(text);

    internal void RemoveLastFindTextElement() => _findController.RemoveLastTextElement();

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

            UiTextRenderer.Prepare(Root, _textShaper);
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

        UiTextRenderer.Prepare(Root, _textShaper);
        UpdateSemantics();
        if (!layoutChanged && !Root.IsVisualDirty)
        {
            return false;
        }

        Span<byte> pixels = Surface.WriteRgba8Pixels();
        ClearBuffer(pixels, ClearColor);
        RenderNode(pixels, Surface.Width, Surface.Height, Root);
        if (_findController.IsOpen)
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
        _textInputController.Dispose();
        FocusManager.Dispose();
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
        if (_findController.MatchElement is not null &&
            !_findController.IsCurrentMatchValid(_findController.MatchElement))
        {
            _ = FindNext();
        }

        _textRenderer.Render(pixels, width, height, text, _textShaper,
            _findController.MatchElement, _findController.MatchStart, _findController.Query.Length);
    }

    internal static FlowDirection GetFlowDirection(UiElement element)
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

    private void RenderFindBar(Span<byte> pixels, int width, int height)
    {
        int barHeight = Math.Min(FindBarHeight, height);
        FillRect(pixels, width, height, 0, height - barHeight, width, barHeight, UiColor.DarkGray);
        DrawBorder(pixels, width, height, 0, height - barHeight, width, barHeight, 1, UiColor.LightGray);
        string label = string.Concat("Find: ", _findController.Query, "   Enter/Shift+Enter: Next/Previous   Esc: Close");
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

    internal bool IsAvailableDescendant(UiElement element)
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

    internal static void FillRect(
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
