using System.Buffers;
using System.Globalization;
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
        List<ShapedLine> lines = BreakLines(source, actualStyle, actualStyle.MaxWidth, text.Length);
        float lineAdvance = ResolveLineHeight(actualStyle);
        float ascent = actualStyle.FontFace.Ascent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm;
        float descent = actualStyle.FontFace.Descent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm;
        float caretHeight = MathF.Max(0, ascent - descent);
        List<DrawingPositionedGlyph> positioned = [];
        List<DrawingTextCluster> clusters = [];
        DrawingTextLine[] textLines = new DrawingTextLine[lines.Count];
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            ShapedLine shapedLine = lines[lineIndex];
            List<TextGlyph> line = shapedLine.Glyphs;
            float width = LineWidth(line, actualStyle);
            float x = GetAlignmentOffset(actualStyle.Alignment, actualStyle.MaxWidth, width);
            float lineStartX = x;
            float baseline = lineIndex * lineAdvance;
            int i = 0;
            while (i < line.Count)
            {
                TextGlyph first = line[i];
                int clusterIndex = first.CharacterIndex;
                int clusterLength = first.CharacterLength;
                float leadingX = x;
                do
                {
                    TextGlyph glyph = line[i];
                    if (glyph.GlyphId != 0)
                    {
                        DrawingGlyphMetrics metrics = actualStyle.FontFace.GetGlyphMetrics(glyph.GlyphId, actualStyle.FontSize);
                        positioned.Add(new DrawingPositionedGlyph(glyph.GlyphId, new Vector2(x, baseline), metrics));
                        x += metrics.Advance + actualStyle.LetterSpacing;
                        if (i + 1 < line.Count && actualStyle.FontFace is IDrawingKerningFontFace kerning)
                        {
                            x += kerning.GetKerning(glyph.GlyphId, line[i + 1].GlyphId, actualStyle.FontSize);
                        }
                    }

                    i++;
                }
                while (i < line.Count && line[i].CharacterIndex == clusterIndex);

                clusters.Add(new DrawingTextCluster(clusterIndex, clusterLength, lineIndex, leadingX, x));
            }

            float baselineTop = baseline - ascent;
            textLines[lineIndex] = new DrawingTextLine(shapedLine.CharacterIndex, shapedLine.CharacterLength,
                lineStartX, x, baselineTop, caretHeight);
        }

        return new DrawingGlyphRun(style.FontFace, style.FontSize, positioned.ToArray(), clusters.ToArray(), textLines);
    }

    /// <inheritdoc />
    public DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity)
    {
        ValidateStyle(style);
        DrawingTextStyle actualStyle = style;
        List<TextGlyph> source = Decode(text, actualStyle.FontFace, actualStyle.FontSize);
        float wrapWidth = float.IsPositiveInfinity(maxWidth) ? actualStyle.MaxWidth : maxWidth;
        List<ShapedLine> lines = BreakLines(source, actualStyle, wrapWidth, text.Length);
        float width = lines.Count == 0 ? 0 : lines.Max(line => LineWidth(line.Glyphs, actualStyle));
        float ascent = actualStyle.FontFace.Ascent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm;
        float height = lines.Count == 0 ? 0 : ascent - actualStyle.FontFace.Descent * actualStyle.FontSize / actualStyle.FontFace.UnitsPerEm +
            (lines.Count - 1) * ResolveLineHeight(actualStyle);
        return new DrawingTextMetrics(width, height, ascent, lines.Count);
    }

    private static List<TextGlyph> Decode(ReadOnlySpan<char> text, IDrawingFontFace face, float fontSize)
    {
        int[] clusterStarts = StringInfo.ParseCombiningCharacters(text.ToString());
        List<TextGlyph> result = [];
        int index = 0;
        int clusterIndex = 0;
        while (index < text.Length)
        {
            while (clusterIndex + 1 < clusterStarts.Length && index >= clusterStarts[clusterIndex + 1])
            {
                clusterIndex++;
            }

            int sourceStart = clusterStarts.Length == 0 ? index : clusterStarts[clusterIndex];
            int sourceEnd = clusterIndex + 1 < clusterStarts.Length ? clusterStarts[clusterIndex + 1] : text.Length;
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

                result.Add(new TextGlyph(0, '\n', sourceStart, sourceEnd - sourceStart));
                continue;
            }
            if (rune.Value == '\n')
            {
                result.Add(new TextGlyph(0, '\n', sourceStart, sourceEnd - sourceStart));
                continue;
            }
            uint id = face.TryGetGlyphId(rune.Value, out uint mapped) ? mapped : 0;
            result.Add(new TextGlyph(id, rune.Value, sourceStart, sourceEnd - sourceStart));
        }
        return result;
    }

    private static List<ShapedLine> BreakLines(List<TextGlyph> glyphs, in DrawingTextStyle style, float maxWidth, int textLength)
    {
        List<ShapedLine> lines = [];
        List<TextGlyph> line = [];
        int lineStart = 0;
        foreach (TextGlyph glyph in glyphs)
        {
            if (glyph.Character == '\n')
            {
                lines.Add(new ShapedLine(line, lineStart, Math.Max(lineStart, glyph.CharacterIndex)));
                line = [];
                lineStart = glyph.CharacterIndex + glyph.CharacterLength;
                continue;
            }

            line.Add(glyph);
            if (line.Count > 1 && line[^2].CharacterIndex == glyph.CharacterIndex)
            {
                continue;
            }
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
                    lines.Add(new ShapedLine(line, lineStart, LineEnd(line, lineStart)));
                }

                line = [];
                lineStart = glyph.CharacterIndex + glyph.CharacterLength;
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
                    lines.Add(new ShapedLine(line, lineStart, LineEnd(line, lineStart)));
                }

                TrimLeadingWhitespace(remainder);
                line = remainder;
                lineStart = line.Count > 0 ? line[0].CharacterIndex : glyph.CharacterIndex + glyph.CharacterLength;
            }
            else
            {
                int clusterStart = line.FindLastIndex(item => item.CharacterIndex == glyph.CharacterIndex);
                if (clusterStart > 0)
                {
                    List<TextGlyph> remainder = line.GetRange(clusterStart, line.Count - clusterStart);
                    line.RemoveRange(clusterStart, line.Count - clusterStart);
                    lines.Add(new ShapedLine(line, lineStart, LineEnd(line, lineStart)));
                    line = remainder;
                    lineStart = glyph.CharacterIndex;
                }
            }
        }
        if (line.Count > 0 || lines.Count == 0 || glyphs.Count > 0 && glyphs[^1].Character == '\n')
        {
            lines.Add(new ShapedLine(line, lineStart, line.Count == 0 ? textLength : LineEnd(line, lineStart)));
        }

        return lines;
    }

    private static int LineEnd(List<TextGlyph> line, int fallback) =>
        line.Count == 0 ? fallback : line[^1].CharacterIndex + line[^1].CharacterLength;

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

    private readonly record struct TextGlyph(uint GlyphId, int Character, int CharacterIndex, int CharacterLength);
    private readonly record struct ShapedLine(List<TextGlyph> Glyphs, int CharacterIndex, int CharacterLength);
}
