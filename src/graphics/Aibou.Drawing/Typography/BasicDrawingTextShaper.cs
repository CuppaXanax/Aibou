using System.Buffers;
using System.Numerics;
using System.Text;

namespace Aibou.Drawing;

/// <summary>A portable basic Unicode text shaper with wrapping and kerning support.</summary>
public sealed class BasicDrawingTextShaper : IDrawingTextShaper
{
    /// <inheritdoc />
    public DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style)
    {
        ValidateStyle(style);
        DrawingTextStyle actualStyle = style;
        List<TextGlyph> source = Decode(text, actualStyle.FontFace, actualStyle.FontSize);
        List<List<TextGlyph>> lines = BreakLines(source, actualStyle, actualStyle.MaxWidth);
        float lineAdvance = ResolveLineHeight(actualStyle);
        List<DrawingPositionedGlyph> positioned = [];
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            List<TextGlyph> line = lines[lineIndex];
            float width = LineWidth(line, actualStyle);
            float x = GetAlignmentOffset(actualStyle.Alignment, actualStyle.MaxWidth, width);
            float baseline = lineIndex * lineAdvance;
            for (int i = 0; i < line.Count; i++)
            {
                TextGlyph glyph = line[i];
                if (glyph.GlyphId == 0)
                {
                    continue;
                }

                DrawingGlyphMetrics metrics = actualStyle.FontFace.GetGlyphMetrics(glyph.GlyphId, actualStyle.FontSize);
                positioned.Add(new DrawingPositionedGlyph(glyph.GlyphId,
                    new Vector2(x, baseline), metrics));
                x += metrics.Advance + actualStyle.LetterSpacing;
                if (i + 1 < line.Count && actualStyle.FontFace is IDrawingKerningFontFace kerning)
                {
                    x += kerning.GetKerning(glyph.GlyphId, line[i + 1].GlyphId, actualStyle.FontSize);
                }
            }
        }
        return new DrawingGlyphRun(style.FontFace, style.FontSize, positioned.ToArray());
    }

    /// <inheritdoc />
    public DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity)
    {
        ValidateStyle(style);
        DrawingTextStyle actualStyle = style;
        List<TextGlyph> source = Decode(text, actualStyle.FontFace, actualStyle.FontSize);
        float wrapWidth = float.IsPositiveInfinity(maxWidth) ? actualStyle.MaxWidth : maxWidth;
        List<List<TextGlyph>> lines = BreakLines(source, actualStyle, wrapWidth);
        float width = lines.Count == 0 ? 0 : lines.Max(line => LineWidth(line, actualStyle));
        float ascent = actualStyle.FontFace.Ascent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm;
        float height = lines.Count == 0 ? 0 : ascent - actualStyle.FontFace.Descent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm +
            (lines.Count - 1) * ResolveLineHeight(actualStyle);
        return new DrawingTextMetrics(width, height, ascent, lines.Count);
    }

    private static List<TextGlyph> Decode(ReadOnlySpan<char> text, IDrawingFontFace face, float fontSize)
    {
        List<TextGlyph> result = [];
        int index = 0;
        while (index < text.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf16(text[index..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }
            index += consumed;
            if (rune.Value == '\r')
            {
                if (index < text.Length && text[index] == '\n')
                {
                    index++;
                }

                result.Add(new TextGlyph(0, '\n'));
                continue;
            }
            if (rune.Value == '\n')
            {
                result.Add(new TextGlyph(0, '\n'));
                continue;
            }
            uint id = face.TryGetGlyphId(rune.Value, out uint mapped) ? mapped : 0;
            result.Add(new TextGlyph(id, rune.Value));
        }
        return result;
    }

    private static List<List<TextGlyph>> BreakLines(List<TextGlyph> glyphs, in DrawingTextStyle style, float maxWidth)
    {
        List<List<TextGlyph>> lines = [];
        List<TextGlyph> line = [];
        foreach (TextGlyph glyph in glyphs)
        {
            if (glyph.Character == '\n')
            {
                lines.Add(line);
                line = [];
                continue;
            }
            line.Add(glyph);
            if (!float.IsFinite(maxWidth) || maxWidth <= 0 || LineWidth(line, style) <= maxWidth)
            {
                continue;
            }

            if (Rune.IsWhiteSpace(new Rune(glyph.Character)))
            {
                line.RemoveAt(line.Count - 1);
                TrimTrailingWhitespace(line);
                if (line.Count > 0)
                {
                    lines.Add(line);
                }

                line = [];
                continue;
            }
            int breakAt = -1;
            for (int i = line.Count - 2; i >= 0; i--)
            {
                if (Rune.IsWhiteSpace(new Rune(line[i].Character)))
                {
                    breakAt = i;
                    break;
                }
            }

            if (breakAt >= 0)
            {
                List<TextGlyph> remainder = line.Skip(breakAt + 1).ToList();
                line.RemoveRange(breakAt, line.Count - breakAt);
                TrimTrailingWhitespace(line);
                if (line.Count > 0)
                {
                    lines.Add(line);
                }

                TrimLeadingWhitespace(remainder);
                line = remainder;
            }
            else if (line.Count > 1)
            {
                TextGlyph last = line[^1];
                line.RemoveAt(line.Count - 1);
                lines.Add(line);
                line = [last];
            }
        }
        if (line.Count > 0 || lines.Count == 0 || glyphs.Count > 0 && glyphs[^1].Character == '\n')
        {
            lines.Add(line);
        }

        return lines;
    }

    private static void TrimLeadingWhitespace(List<TextGlyph> line)
    {
        int count = 0;
        while (count < line.Count && Rune.IsWhiteSpace(new Rune(line[count].Character)))
        {
            count++;
        }

        if (count > 0)
        {
            line.RemoveRange(0, count);
        }
    }

    private static void TrimTrailingWhitespace(List<TextGlyph> line)
    {
        int count = line.Count;
        while (count > 0 && Rune.IsWhiteSpace(new Rune(line[count - 1].Character)))
        {
            count--;
        }

        if (count < line.Count)
        {
            line.RemoveRange(count, line.Count - count);
        }
    }

    private static float LineWidth(List<TextGlyph> line, in DrawingTextStyle style)
    {
        float width = 0;
        uint previous = 0;
        for (int i = 0; i < line.Count; i++)
        {
            TextGlyph glyph = line[i];
            if (glyph.GlyphId == 0)
            {
                continue;
            }

            if (previous != 0 && style.FontFace is IDrawingKerningFontFace kerning)
            {
                width += kerning.GetKerning(previous, glyph.GlyphId, style.FontSize);
            }

            width += style.FontFace.GetGlyphMetrics(glyph.GlyphId, style.FontSize).Advance;
            width += style.LetterSpacing;
            previous = glyph.GlyphId;
        }
        return MathF.Max(0, width - (line.Count > 0 ? style.LetterSpacing : 0));
    }

    private static float ResolveLineHeight(in DrawingTextStyle style) => style.LineHeight > 0
        ? style.LineHeight
        : (style.FontFace.Ascent - style.FontFace.Descent + style.FontFace.LineGap) * style.FontSize / style.FontFace.UnitsPerEm;

    private static float GetAlignmentOffset(DrawingTextAlignment alignment, float availableWidth, float width)
    {
        if (!float.IsFinite(availableWidth))
        {
            return 0;
        }

        return alignment switch
        {
            DrawingTextAlignment.Center => MathF.Max(0, availableWidth - width) * 0.5f,
            DrawingTextAlignment.End => MathF.Max(0, availableWidth - width),
            _ => 0
        };
    }

    private static void ValidateStyle(in DrawingTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style.FontFace);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(style.FontSize);
        if (!float.IsFinite(style.FontSize) || style.FontFace.UnitsPerEm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(style), "Font metrics and size must be finite and positive.");
        }
    }

    private readonly record struct TextGlyph(uint GlyphId, int Character);
}
