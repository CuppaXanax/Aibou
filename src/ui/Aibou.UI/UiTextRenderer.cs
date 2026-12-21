using System.Buffers;
using System.Numerics;
using Aibou.Drawing;
using Aibou.Platform;

namespace Aibou.UI;

internal sealed class UiTextRenderer : IDisposable
{
    private const int SelectionRectStackCapacity = 16;
    private readonly SoftwareUiGlyphRunRasterizer _ownedRasterizer = new();
    private IUiGlyphRunRasterizer _rasterizer = null!;

    public IUiGlyphRunRasterizer Rasterizer
    {
        get => _rasterizer;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_rasterizer, value))
            {
                return;
            }

            _rasterizer = value;
        }
    }

    public UiTextRenderer() => _rasterizer = _ownedRasterizer;

    public void Dispose() => _ownedRasterizer.Dispose();

    public static void Prepare(UiElement element, IDrawingTextShaper shaper)
    {
        if (element is UiText text)
        {
            text.GetGlyphRun(shaper, GetFlowDirection(text) == FlowDirection.RightToLeft);
        }

        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            Prepare(children[i], shaper);
        }
    }

    public static int GetTextIndexAt(UiText text, float x, float y, IDrawingTextShaper shaper)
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

        bool rightToLeft = GetFlowDirection(text) == FlowDirection.RightToLeft;
        DrawingGlyphRun? run = text.GetGlyphRun(shaper, rightToLeft);
        int textX = GetTextOriginX(text, run, rightToLeft);
        int index;
        if (run is not null)
        {
            int baselineY = (int)MathF.Floor(text.LayoutRect.Y + text.Padding.Top) + GetBaselineOffset(text);
            index = run.CharIndexAt(new Vector2(x - textX, y - baselineY));
        }
        else
        {
            int advance = UiBitmapFont.AdvanceX * text.EffectiveFontScale;
            float distance = x - textX;
            if (rightToLeft)
            {
                distance = UiBitmapFont.MeasureWidth(text.Text, text.EffectiveFontScale) - distance;
            }

            index = (int)MathF.Round(distance / Math.Max(1, advance));
        }

        return NormalizeGraphemeBoundary(text.Text, Math.Clamp(index, 0, text.Text.Length));
    }

    public void Render(
        Span<byte> pixels,
        int width,
        int height,
        UiText text,
        IDrawingTextShaper shaper,
        UiText? findMatch,
        int findMatchStart,
        int findMatchLength,
        bool highContrast = false)
    {
        UiRect rect = text.LayoutRect;
        bool rightToLeft = GetFlowDirection(text) == FlowDirection.RightToLeft;
        UiRect clip = GetTextClip(text);
        DrawingGlyphRun? glyphRun = text.GetGlyphRun(shaper, rightToLeft);
        int tx = GetTextOriginX(text, glyphRun, rightToLeft);
        int ty = (int)MathF.Floor(rect.Y + text.Padding.Top);
        int geometryY = glyphRun is null ? ty : ty + GetBaselineOffset(text);

        int selectionStart = 0;
        int selectionLength = 0;
        UiColor selectionColor = highContrast ? UiColor.Yellow : UiColor.Blue;
        UiColor selectedTextColor = highContrast ? UiColor.Black : UiColor.White;
        if (text is UiTextBox textBox)
        {
            selectionStart = textBox.SelectionStart;
            selectionLength = textBox.SelectionLength;
        }
        else if (text is UiSelectableText selectable)
        {
            selectionStart = selectable.SelectionStart;
            selectionLength = selectable.SelectionLength;
            selectionColor = highContrast ? UiColor.Yellow : selectable.SelectionColor;
            selectedTextColor = highContrast ? UiColor.Black : selectable.SelectionTextColor;
        }

        if (selectionLength > 0)
        {
            DrawTextRange(pixels, width, height, text, glyphRun, tx, geometryY,
                selectionStart, selectionLength, selectionColor, clip);
        }

        bool hasFindMatch = ReferenceEquals(text, findMatch) &&
            findMatchStart >= 0 && findMatchLength > 0 &&
            findMatchStart + findMatchLength <= text.Text.Length;
        if (hasFindMatch)
        {
            DrawTextRange(pixels, width, height, text, glyphRun, tx, geometryY,
                findMatchStart, findMatchLength, UiColor.Yellow, clip);
        }

        if (glyphRun is not null)
        {
            _rasterizer.DrawGlyphRun(pixels, width, height, glyphRun, new Vector2(tx, geometryY),
                highContrast ? UiColor.White : text.TextColor, clip);
            if (selectionLength > 0)
            {
                DrawGlyphRunRange(pixels, width, height, glyphRun, tx, geometryY,
                    selectionStart, selectionLength, selectedTextColor, clip);
            }
        }
        else if (!string.IsNullOrEmpty(text.Text))
        {
            UiBitmapFont.DrawText(pixels, width, height, tx, ty, text.Text,
                highContrast ? UiColor.White : text.TextColor, text.EffectiveFontScale, rightToLeft, clip);
            if (selectionLength > 0)
            {
                string selected = text.Text.Substring(selectionStart, selectionLength);
                int selectionStartX = GetFallbackCaretX(text, tx, selectionStart, rightToLeft);
                int selectionEndX = GetFallbackCaretX(text, tx, selectionStart + selectionLength, rightToLeft);
                int selectedX = rightToLeft ? Math.Min(selectionStartX, selectionEndX) : selectionStartX;
                UiBitmapFont.DrawText(pixels, width, height,
                    selectedX, ty,
                    selected, selectedTextColor, text.EffectiveFontScale, rightToLeft, clip);
            }
        }

        if (text is UiTextBox input)
        {
            DrawComposition(pixels, width, height, input, glyphRun, tx, ty, geometryY, rightToLeft, highContrast, clip);
            if (input.IsFocused && input.SelectionLength == 0)
            {
                DrawTextCaret(pixels, width, height, input, glyphRun, tx, geometryY, rightToLeft, highContrast, clip);
            }
        }
        else if (text is UiSelectableText selectableText && selectableText.IsFocused &&
            selectableText.SelectionLength == 0)
        {
            DrawTextCaret(pixels, width, height, selectableText, glyphRun, tx, geometryY, rightToLeft, highContrast, clip);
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
        bool rightToLeft,
        bool highContrast,
        UiRect clip)
    {
        if (textBox.CompositionLength > 0)
        {
            DrawTextUnderline(pixels, width, height, textBox, glyphRun, textX, geometryY, rightToLeft,
                textBox.CompositionStart, textBox.CompositionLength, clip);
        }

        if (textBox.CompositionText.Length == 0)
        {
            return;
        }

        int index = Math.Clamp(textBox.CompositionStart, 0, textBox.Text.Length);
        int compositionX = GetCaretX(textBox, glyphRun, textX, index, rightToLeft);
        int compositionWidth = (int)MathF.Ceiling(UiBitmapFont.MeasureWidth(textBox.CompositionText, textBox.EffectiveFontScale));
        int compositionDrawX = rightToLeft ? compositionX - compositionWidth : compositionX;
        UiBitmapFont.DrawText(pixels, width, height, compositionDrawX, textY,
            textBox.CompositionText, highContrast ? UiColor.White : textBox.TextColor, textBox.EffectiveFontScale, rightToLeft, clip);
        if (textBox.CompositionLength == 0)
        {
            int underlineX = rightToLeft ? compositionDrawX : compositionX;
            FillClippedRect(pixels, width, height, underlineX,
                textY + (int)UiBitmapFont.MeasureHeight(textBox.EffectiveFontScale) - 1,
                Math.Max(1, compositionWidth), 1, UiColor.Yellow, clip);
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
        UiColor color,
        UiRect clip)
    {
        if (glyphRun is not null)
        {
            Span<DrawingRect> rects = stackalloc DrawingRect[SelectionRectStackCapacity];
            int rectCount = glyphRun.GetSelectionRects(start, length, rects);
            DrawingRect[]? rented = null;
            if (rectCount > rects.Length)
            {
                rented = ArrayPool<DrawingRect>.Shared.Rent(rectCount);
                rects = rented;
                _ = glyphRun.GetSelectionRects(start, length, rects);
            }

            try
            {
                for (int i = 0; i < rectCount; i++)
                {
                    DrawingRect range = rects[i];
                    FillClippedRect(pixels, width, height,
                        textX + (int)MathF.Floor(range.X),
                        textY + (int)MathF.Floor(range.Y),
                        Math.Max(1, (int)MathF.Ceiling(range.Width)),
                        Math.Max(1, (int)MathF.Ceiling(range.Height)),
                        color, clip);
                }
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<DrawingRect>.Shared.Return(rented);
                }
            }

            if (rectCount > 0)
            {
                return;
            }
        }

        bool rtl = GetFlowDirection(text) == FlowDirection.RightToLeft;
        int firstX = GetFallbackCaretX(text, textX, start, rtl);
        int lastX = GetFallbackCaretX(text, textX, start + length, rtl);
        FillClippedRect(pixels, width, height,
            Math.Min(firstX, lastX),
            textY,
            Math.Max(1, Math.Abs(lastX - firstX)),
            (int)UiBitmapFont.MeasureHeight(text.EffectiveFontScale),
            color, clip);
    }

    private void DrawGlyphRunRange(
        Span<byte> pixels,
        int width,
        int height,
        DrawingGlyphRun glyphRun,
        int textX,
        int textY,
        int start,
        int length,
        UiColor color,
        UiRect clip)
    {
        Span<DrawingRect> rects = stackalloc DrawingRect[SelectionRectStackCapacity];
        int rectCount = glyphRun.GetSelectionRects(start, length, rects);
        DrawingRect[]? rented = null;
        if (rectCount > rects.Length)
        {
            rented = ArrayPool<DrawingRect>.Shared.Rent(rectCount);
            rects = rented;
            _ = glyphRun.GetSelectionRects(start, length, rects);
        }

        try
        {
            for (int i = 0; i < rectCount; i++)
            {
                DrawingRect range = rects[i];
                UiRect rangeClip = Intersect(clip, new UiRect(
                    textX + range.X, textY + range.Y, range.Width, range.Height));
                _rasterizer.DrawGlyphRun(pixels, width, height, glyphRun,
                    new Vector2(textX, textY),
                    color,
                    rangeClip);
            }
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<DrawingRect>.Shared.Return(rented);
            }
        }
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
        int length,
        UiRect clip)
    {
        if (glyphRun is not null)
        {
            Span<DrawingRect> rects = stackalloc DrawingRect[SelectionRectStackCapacity];
            int rectCount = glyphRun.GetSelectionRects(start, length, rects);
            DrawingRect[]? rented = null;
            if (rectCount > rects.Length)
            {
                rented = ArrayPool<DrawingRect>.Shared.Rent(rectCount);
                rects = rented;
                _ = glyphRun.GetSelectionRects(start, length, rects);
            }

            try
            {
                for (int i = 0; i < rectCount; i++)
                {
                    DrawingRect range = rects[i];
                    int x = textX + (int)MathF.Floor(range.X);
                    int underlineY = textY + (int)MathF.Ceiling(range.Y + range.Height) - 1;
                    FillClippedRect(pixels, width, height, x, underlineY,
                        Math.Max(1, (int)MathF.Ceiling(range.Width)), 1, UiColor.Yellow, clip);
                }
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<DrawingRect>.Shared.Return(rented);
                }
            }

            if (rectCount > 0)
            {
                return;
            }
        }

        int first = GetFallbackCaretX(text, textX, start, rightToLeft);
        int last = GetFallbackCaretX(text, textX, start + length, rightToLeft);
        FillClippedRect(pixels, width, height, Math.Min(first, last),
            textY + (int)UiBitmapFont.MeasureHeight(text.EffectiveFontScale) - 1,
            Math.Max(1, Math.Abs(last - first)), 1, UiColor.Yellow, clip);
    }

    private static void DrawTextCaret(
        Span<byte> pixels,
        int width,
        int height,
        UiText text,
        DrawingGlyphRun? glyphRun,
        int textX,
        int textY,
        bool rightToLeft,
        bool highContrast,
        UiRect clip)
    {
        int caretIndex = text switch
        {
            UiTextBox textBox => textBox.CaretIndex,
            UiSelectableText selectable => selectable.CaretIndex,
            _ => 0
        };
        int caretX;
        int caretY = textY;
        int caretHeight = (int)UiBitmapFont.MeasureHeight(text.EffectiveFontScale);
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

        FillClippedRect(pixels, width, height, caretX, caretY, 1, caretHeight,
            highContrast ? UiColor.White : text.TextColor, clip);
    }

    private static UiRect GetTextClip(UiText text) => new(
        text.LayoutRect.X + text.Padding.Left,
        text.LayoutRect.Y + text.Padding.Top,
        Math.Max(0, text.LayoutRect.Width - text.Padding.Horizontal),
        Math.Max(0, text.LayoutRect.Height - text.Padding.Vertical));

    private static UiRect Intersect(UiRect first, UiRect second)
    {
        float left = MathF.Max(first.X, second.X);
        float top = MathF.Max(first.Y, second.Y);
        float right = MathF.Min(first.Right, second.Right);
        float bottom = MathF.Min(first.Bottom, second.Bottom);
        return new UiRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static void FillClippedRect(
        Span<byte> pixels,
        int width,
        int height,
        int x,
        int y,
        int rectWidth,
        int rectHeight,
        UiColor color,
        UiRect clip)
    {
        int left = Math.Max(x, (int)MathF.Floor(clip.X));
        int top = Math.Max(y, (int)MathF.Floor(clip.Y));
        int right = Math.Min(x + rectWidth, (int)MathF.Ceiling(clip.Right));
        int bottom = Math.Min(y + rectHeight, (int)MathF.Ceiling(clip.Bottom));
        if (right > left && bottom > top)
        {
            UiSurfaceHost.FillRect(pixels, width, height, left, top, right - left, bottom - top, color);
        }
    }

    private static int GetCaretX(UiText text, DrawingGlyphRun? glyphRun, int textX, int index, bool rightToLeft) =>
        glyphRun is not null
            ? textX + (int)MathF.Round(glyphRun.GetCaretBounds(index).X)
            : GetFallbackCaretX(text, textX, index, rightToLeft);

    internal static int GetTextOriginX(UiText text, DrawingGlyphRun? run, bool rightToLeft)
    {
        if (run is not null)
        {
            int left = (int)MathF.Floor(text.LayoutRect.X + text.Padding.Left);
            if (!rightToLeft)
            {
                return left;
            }

            float maxX = 0f;
            foreach (DrawingTextLine line in run.Lines.Span)
            {
                maxX = MathF.Max(maxX, MathF.Max(line.LeadingX, line.TrailingX));
            }

            float availableWidth = text.LayoutRect.Width - text.Padding.Horizontal;
            return left + (int)MathF.Floor(availableWidth - maxX);
        }

        int textWidth = (int)MathF.Ceiling(UiBitmapFont.MeasureWidth(text.Text, text.EffectiveFontScale));
        return (int)MathF.Floor(rightToLeft
            ? text.LayoutRect.Right - text.Padding.Right - textWidth
            : text.LayoutRect.X + text.Padding.Left);
    }

    internal static int GetBaselineOffset(UiText text) =>
        (int)MathF.Ceiling(text.FontFace.Ascent * text.EffectiveFontSize / text.FontFace.UnitsPerEm);

    private static int GetFallbackCaretX(UiText text, int textX, int index, bool rightToLeft)
    {
        int clamped = Math.Clamp(index, 0, text.Text.Length);
        int advance = UiBitmapFont.AdvanceX * text.EffectiveFontScale;
        return rightToLeft
            ? clamped == text.Text.Length
                ? textX
                : textX + (int)MathF.Round(UiBitmapFont.MeasureWidth(text.Text, text.EffectiveFontScale)) - clamped * advance
            : textX + clamped * advance;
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
}
