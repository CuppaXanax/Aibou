using Aibou.Platform;
using Aibou.Surfaces;

namespace Aibou.UI;

/// <summary>
/// Hosts a retained <see cref="UiElement"/> tree on a <see cref="PixelSurface"/>, executing layout, pointer hit-testing,
/// focus management, and software RGBA8 rendering with dirty-rectangle tracking.
/// </summary>
public sealed class UiSurfaceHost : IDisposable
{
    private readonly UiLayoutEngine _layoutEngine = new();
    private UiButton? _hoveredButton;
    private UiButton? _pressedButton;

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
        Surface.PointerEventHandler = HandlePointerEvent;
    }

    /// <summary>Gets the owned RGBA8 <see cref="PixelSurface"/>.</summary>
    public PixelSurface Surface { get; }

    /// <summary>Gets the root <see cref="UiElement"/> of the hosted UI tree.</summary>
    public UiElement Root { get; }

    /// <summary>Gets the <see cref="UiFocusManager"/> governing keyboard and gamepad focus for this surface.</summary>
    public UiFocusManager FocusManager { get; }

    /// <summary>Gets or sets the surface clear color applied before rendering dirty frames.</summary>
    public UiColor ClearColor { get; set; } = UiColor.Transparent;

    /// <summary>
    /// Runs layout and renders the UI tree into <see cref="Surface"/> if layout or visuals are dirty.
    /// </summary>
    /// <returns><see langword="true"/> if pixels were re-rendered; <see langword="false"/> if the UI tree was clean.</returns>
    public bool UpdateAndRender()
    {
        bool layoutChanged = _layoutEngine.Layout(Root, Surface.Width, Surface.Height);
        if (!layoutChanged && !Root.IsVisualDirty)
        {
            return false;
        }

        Span<byte> pixels = Surface.WriteRgba8Pixels();
        ClearBuffer(pixels, ClearColor);
        RenderNode(pixels, Surface.Width, Surface.Height, Root);
        ClearVisualDirtyRecursive(Root);
        Surface.MarkDirty(new SurfaceDirtyRect(0, 0, Surface.Width, Surface.Height));
        return true;
    }

    /// <summary>
    /// Disposes managed resources owned by this host.
    /// </summary>
    public void Dispose()
    {
        Surface.PointerEventHandler = null;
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
            if (_pressedButton is not null)
            {
                _pressedButton.IsPressed = false;
            }

            _pressedButton = hitButton;
            if (_pressedButton is not null)
            {
                _pressedButton.IsPressed = true;
                FocusManager.SetFocus(_pressedButton);
            }
            else if (hit is not null && hit.Focusable)
            {
                FocusManager.SetFocus(hit);
            }
        }
        else if (e.Kind == SurfacePointerEventKind.Up && e.Button == MouseButton.Left)
        {
            UiButton? pressed = _pressedButton;
            _pressedButton = null;
            if (pressed is not null)
            {
                pressed.IsPressed = false;
                if (pressed.Visible && pressed.LayoutRect.Contains(e.LocalX, e.LocalY))
                {
                    pressed.Click();
                }
            }
        }
    }

    private static UiElement? HitTest(UiElement node, float x, float y)
    {
        if (!node.Visible || !node.LayoutRect.Contains(x, y))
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

    private static void RenderNode(Span<byte> pixels, int width, int height, UiElement node)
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

                if (button.IsFocused)
                {
                    DrawBorder(pixels, width, height, rx, ry, rw, rh, 2, UiColor.Yellow);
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
                if (!string.IsNullOrEmpty(text.Text))
                {
                    int tx = (int)MathF.Floor(rect.X + text.Padding.Left);
                    int ty = (int)MathF.Floor(rect.Y + text.Padding.Top);
                    UiBitmapFont.DrawText(pixels, width, height, tx, ty, text.Text, text.TextColor, text.FontScale);
                }

                break;
        }

        List<UiElement> children = node.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            RenderNode(pixels, width, height, children[i]);
        }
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
