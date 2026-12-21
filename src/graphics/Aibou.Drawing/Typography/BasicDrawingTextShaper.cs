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
                        DrawingGlyphMetrics metrics = GetGlyphMetrics(actualStyle, glyph.GlyphId);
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

        return new DrawingGlyphRun(style.FontFace, style.FontSize, positioned.ToArray(),
            clusters.ToArray(), textLines, style.Variations);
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
        List<TextGlyph> result = [];
        int index = 0;
        while (index < text.Length)
        {
            int sourceStart = index;
            int clusterLength = StringInfo.GetNextTextElementLength(text[index..]);
            int sourceEnd = sourceStart + clusterLength;
            OperationStatus status = Rune.DecodeFromUtf16(text[index..sourceEnd], out Rune firstRune, out int consumed);
            if (status != OperationStatus.Done)
            {
                firstRune = Rune.ReplacementChar;
                consumed = 1;
            }

            if (firstRune.Value is '\r' or '\n')
            {
                result.Add(new TextGlyph(0, '\n', sourceStart, clusterLength));
                index = sourceEnd;
                continue;
            }

            while (index < sourceEnd)
            {
                status = Rune.DecodeFromUtf16(text[index..sourceEnd], out Rune rune, out consumed);
                if (status != OperationStatus.Done)
                {
                    rune = Rune.ReplacementChar;
                    consumed = 1;
                }

                uint id = face.TryGetGlyphId(rune.Value, out uint mapped) ? mapped : 0;
                result.Add(new TextGlyph(id, rune.Value, sourceStart, clusterLength));
                index += consumed;
            }
        }
        return result;
    }

    private static List<ShapedLine> BreakLines(List<TextGlyph> glyphs, in DrawingTextStyle style, float maxWidth, int textLength)
    {
        List<ShapedLine> lines = [];
        List<TextGlyph> line = [];
        int lineStart = 0;
        int sourceIndex = 0;
        while (sourceIndex < glyphs.Count)
        {
            TextGlyph glyph = glyphs[sourceIndex];
            if (glyph.Character == '\n')
            {
                lines.Add(CreateShapedLine(line, lineStart, Math.Max(lineStart, glyph.CharacterIndex)));
                line = [];
                lineStart = glyph.CharacterIndex + glyph.CharacterLength;
                sourceIndex++;
                continue;
            }

            int clusterCount = 1;
            while (sourceIndex + clusterCount < glyphs.Count &&
                glyphs[sourceIndex + clusterCount].CharacterIndex == glyph.CharacterIndex)
            {
                clusterCount++;
            }
            for (int i = 0; i < clusterCount; i++)
            {
                line.Add(glyphs[sourceIndex + i]);
            }
            sourceIndex += clusterCount;

            if (!float.IsFinite(maxWidth) || maxWidth <= 0 || LineWidth(line, style) <= maxWidth)
            {
                continue;
            }

            if (Rune.IsWhiteSpace(new Rune(glyph.Character)))
            {
                line.RemoveRange(line.Count - clusterCount, clusterCount);
                TrimTrailingWhitespace(line);
                if (line.Count > 0)
                {
                    lines.Add(CreateShapedLine(line, lineStart, LineEnd(line, lineStart)));
                }

                line = [];
                lineStart = glyph.CharacterIndex + glyph.CharacterLength;
                continue;
            }
            int breakAt = -1;
            int breakEnd = -1;
            for (int i = line.Count - clusterCount - 1; i >= 0;)
            {
                int candidateStart = i;
                int candidateIndex = line[i].CharacterIndex;
                while (candidateStart > 0 && line[candidateStart - 1].CharacterIndex == candidateIndex)
                {
                    candidateStart--;
                }

                if (Rune.IsWhiteSpace(new Rune(line[candidateStart].Character)))
                {
                    breakAt = candidateStart;
                    breakEnd = i + 1;
                    break;
                }

                i = candidateStart - 1;
            }

            if (breakAt >= 0)
            {
                List<TextGlyph> remainder = line.Skip(breakEnd).ToList();
                line.RemoveRange(breakAt, line.Count - breakAt);
                TrimTrailingWhitespace(line);
                if (line.Count > 0)
                {
                    lines.Add(CreateShapedLine(line, lineStart, LineEnd(line, lineStart)));
                }

                TrimLeadingWhitespace(remainder);
                line = remainder;
                lineStart = line.Count > 0 ? line[0].CharacterIndex : glyph.CharacterIndex + glyph.CharacterLength;
            }
            else
            {
                int clusterStart = line.Count - clusterCount;
                if (clusterStart > 0)
                {
                    List<TextGlyph> remainder = line.GetRange(clusterStart, clusterCount);
                    line.RemoveRange(clusterStart, clusterCount);
                    lines.Add(CreateShapedLine(line, lineStart, LineEnd(line, lineStart)));
                    line = remainder;
                    lineStart = glyph.CharacterIndex;
                }
            }
        }
        if (line.Count > 0 || lines.Count == 0 || glyphs.Count > 0 && glyphs[^1].Character == '\n')
        {
            lines.Add(CreateShapedLine(line, lineStart, line.Count == 0 ? textLength : LineEnd(line, lineStart)));
        }

        return lines;
    }

    private static ShapedLine CreateShapedLine(List<TextGlyph> glyphs, int startIndex, int endIndex) =>
        new(glyphs, startIndex, Math.Max(0, endIndex - startIndex));

    private static int LineEnd(List<TextGlyph> line, int fallback) =>
        line.Count == 0 ? fallback : line[^1].CharacterIndex + line[^1].CharacterLength;

    private static void TrimLeadingWhitespace(List<TextGlyph> line)
    {
        int count = 0;
        while (count < line.Count && Rune.IsWhiteSpace(new Rune(line[count].Character)))
        {
            int clusterIndex = line[count].CharacterIndex;
            do
            {
                count++;
            }
            while (count < line.Count && line[count].CharacterIndex == clusterIndex);
        }

        if (count > 0)
        {
            line.RemoveRange(0, count);
        }
    }

    private static void TrimTrailingWhitespace(List<TextGlyph> line)
    {
        int count = line.Count;
        while (count > 0)
        {
            int clusterIndex = line[count - 1].CharacterIndex;
            int clusterStart = count - 1;
            while (clusterStart > 0 && line[clusterStart - 1].CharacterIndex == clusterIndex)
            {
                clusterStart--;
            }

            if (!Rune.IsWhiteSpace(new Rune(line[clusterStart].Character)))
            {
                break;
            }

            count = clusterStart;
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

            width += GetGlyphMetrics(style, glyph.GlyphId).Advance;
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
        ArgumentNullException.ThrowIfNull(style.Variations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(style.FontSize);
        if (!float.IsFinite(style.FontSize) || style.FontFace.UnitsPerEm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(style), "Font metrics and size must be finite and positive.");
        }
    }

    private static DrawingGlyphMetrics GetGlyphMetrics(in DrawingTextStyle style, uint glyphId) =>
        style.FontFace is IDrawingVariableFontFace variable
            ? variable.GetGlyphMetrics(glyphId, style.FontSize, style.Variations)
            : style.FontFace.GetGlyphMetrics(glyphId, style.FontSize);

    private readonly record struct TextGlyph(uint GlyphId, int Character, int CharacterIndex, int CharacterLength);
    private readonly record struct ShapedLine(List<TextGlyph> Glyphs, int CharacterIndex, int CharacterLength);
}
