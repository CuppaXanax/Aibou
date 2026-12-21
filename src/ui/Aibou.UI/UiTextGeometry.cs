using System.Numerics;
using Aibou.Drawing;

namespace Aibou.UI;

internal static class UiTextGeometry
{
    public static DrawingGlyphRun ToRightToLeft(DrawingGlyphRun run)
    {
        ReadOnlySpan<DrawingTextCluster> sourceClusters = run.Clusters.Span;
        ReadOnlySpan<DrawingTextLine> sourceLines = run.Lines.Span;
        if (sourceClusters.IsEmpty || sourceLines.IsEmpty)
        {
            return run;
        }

        var lineLeft = new float[sourceLines.Length];
        var lineRight = new float[sourceLines.Length];
        var lines = new DrawingTextLine[sourceLines.Length];
        for (int lineIndex = 0; lineIndex < sourceLines.Length; lineIndex++)
        {
            DrawingTextLine line = sourceLines[lineIndex];
            float left = MathF.Min(line.LeadingX, line.TrailingX);
            float right = MathF.Max(line.LeadingX, line.TrailingX);
            foreach (DrawingTextCluster cluster in sourceClusters)
            {
                if (cluster.LineIndex != lineIndex)
                {
                    continue;
                }

                left = MathF.Min(left, MathF.Min(cluster.LeadingX, cluster.TrailingX));
                right = MathF.Max(right, MathF.Max(cluster.LeadingX, cluster.TrailingX));
            }

            lineLeft[lineIndex] = left;
            lineRight[lineIndex] = right;
        }

        float blockWidth = 0f;
        for (int lineIndex = 0; lineIndex < lineLeft.Length; lineIndex++)
        {
            blockWidth = MathF.Max(blockWidth, lineRight[lineIndex] - lineLeft[lineIndex]);
        }

        for (int lineIndex = 0; lineIndex < sourceLines.Length; lineIndex++)
        {
            DrawingTextLine line = sourceLines[lineIndex];
            float shift = blockWidth - (lineRight[lineIndex] - lineLeft[lineIndex]);
            lineLeft[lineIndex] += shift;
            lineRight[lineIndex] += shift;
            lines[lineIndex] = new DrawingTextLine(
                line.CharacterIndex,
                line.CharacterLength,
                lineLeft[lineIndex] + lineRight[lineIndex] - line.LeadingX,
                lineLeft[lineIndex] + lineRight[lineIndex] - line.TrailingX,
                line.Top,
                line.Height);
        }

        var clusters = new DrawingTextCluster[sourceClusters.Length];
        for (int i = 0; i < sourceClusters.Length; i++)
        {
            DrawingTextCluster cluster = sourceClusters[i];
            float left = lineLeft[cluster.LineIndex];
            float right = lineRight[cluster.LineIndex];
            clusters[i] = new DrawingTextCluster(
                cluster.CharacterIndex,
                cluster.CharacterLength,
                cluster.LineIndex,
                left + right - cluster.LeadingX,
                left + right - cluster.TrailingX);
        }

        ReadOnlySpan<DrawingPositionedGlyph> sourceGlyphs = run.Glyphs.Span;
        var glyphs = new DrawingPositionedGlyph[sourceGlyphs.Length];
        float ascent = run.FontFace.Ascent * run.FontSize / run.FontFace.UnitsPerEm;
        for (int glyphIndex = 0; glyphIndex < sourceGlyphs.Length; glyphIndex++)
        {
            DrawingPositionedGlyph glyph = sourceGlyphs[glyphIndex];
            int lineIndex = FindLine(sourceLines, glyph.Position.Y, ascent);
            int clusterIndex = FindCluster(sourceClusters, lineIndex, glyph.Position.X);
            if (clusterIndex < 0)
            {
                glyphs[glyphIndex] = glyph;
                continue;
            }

            DrawingTextCluster cluster = sourceClusters[clusterIndex];
            float oldLeft = MathF.Min(cluster.LeadingX, cluster.TrailingX);
            float newLeft = lineLeft[lineIndex] + lineRight[lineIndex] -
                MathF.Max(cluster.LeadingX, cluster.TrailingX);
            float x = newLeft + glyph.Position.X - oldLeft;
            glyphs[glyphIndex] = new DrawingPositionedGlyph(
                glyph.GlyphId,
                new Vector2(x, glyph.Position.Y),
                glyph.Metrics);
        }

        return new DrawingGlyphRun(run.FontFace, run.FontSize, glyphs, clusters, lines, run.Variations);
    }

    private static int FindLine(ReadOnlySpan<DrawingTextLine> lines, float baseline, float ascent)
    {
        int best = 0;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < lines.Length; i++)
        {
            float candidate = MathF.Abs(baseline - (lines[i].Top + ascent));
            if (candidate < distance)
            {
                best = i;
                distance = candidate;
            }
        }

        return best;
    }

    private static int FindCluster(ReadOnlySpan<DrawingTextCluster> clusters, int lineIndex, float x)
    {
        int nearest = -1;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < clusters.Length; i++)
        {
            DrawingTextCluster cluster = clusters[i];
            if (cluster.LineIndex != lineIndex)
            {
                continue;
            }

            float left = MathF.Min(cluster.LeadingX, cluster.TrailingX);
            float right = MathF.Max(cluster.LeadingX, cluster.TrailingX);
            float candidate = x < left ? left - x : x > right ? x - right : 0f;
            if (candidate < distance)
            {
                nearest = i;
                distance = candidate;
                if (distance == 0f)
                {
                    break;
                }
            }
        }

        return nearest;
    }
}
