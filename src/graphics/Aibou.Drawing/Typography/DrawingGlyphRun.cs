using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Glyphs shaped for a font face and size.</summary>
public sealed class DrawingGlyphRun
{
    private readonly DrawingPositionedGlyph[] _glyphs;
    private readonly DrawingTextCluster[] _clusters;
    private readonly DrawingTextLine[] _lines;

    /// <summary>Creates a positioned glyph run without source-text metadata.</summary>
    public DrawingGlyphRun(IDrawingFontFace fontFace, float fontSize, ReadOnlySpan<DrawingPositionedGlyph> glyphs)
        : this(fontFace, fontSize, glyphs, [], [], DrawingFontVariations.Empty)
    {
    }

    /// <summary>Creates a positioned glyph run without source-text metadata and retains variation coordinates.</summary>
    public DrawingGlyphRun(
        IDrawingFontFace fontFace,
        float fontSize,
        ReadOnlySpan<DrawingPositionedGlyph> glyphs,
        DrawingFontVariations variations)
        : this(fontFace, fontSize, glyphs, [], [], variations)
    {
    }

    /// <summary>Creates a positioned glyph run with UTF-16 cluster and line metadata.</summary>
    public DrawingGlyphRun(
        IDrawingFontFace fontFace,
        float fontSize,
        ReadOnlySpan<DrawingPositionedGlyph> glyphs,
        ReadOnlySpan<DrawingTextCluster> clusters,
        ReadOnlySpan<DrawingTextLine> lines)
        : this(fontFace, fontSize, glyphs, clusters, lines, DrawingFontVariations.Empty)
    {
    }

    /// <summary>Creates a positioned glyph run with text metadata and immutable variation coordinates.</summary>
    public DrawingGlyphRun(
        IDrawingFontFace fontFace,
        float fontSize,
        ReadOnlySpan<DrawingPositionedGlyph> glyphs,
        ReadOnlySpan<DrawingTextCluster> clusters,
        ReadOnlySpan<DrawingTextLine> lines,
        DrawingFontVariations variations)
    {
        FontFace = fontFace ?? throw new ArgumentNullException(nameof(fontFace));
        Variations = variations ?? throw new ArgumentNullException(nameof(variations));
        FontSize = fontSize;
        _glyphs = glyphs.ToArray();
        _clusters = clusters.ToArray();
        _lines = lines.ToArray();
        foreach (DrawingTextCluster cluster in _clusters)
        {
            if (cluster.CharacterIndex < 0 || cluster.CharacterLength <= 0 ||
                (long)cluster.CharacterIndex + cluster.CharacterLength > int.MaxValue ||
                (uint)cluster.LineIndex >= (uint)_lines.Length ||
                !float.IsFinite(cluster.LeadingX) || !float.IsFinite(cluster.TrailingX))
            {
                throw new ArgumentOutOfRangeException(nameof(clusters), "Clusters need a non-negative UTF-16 range and a valid line index.");
            }

            DrawingTextLine line = _lines[cluster.LineIndex];
            if (cluster.CharacterIndex < line.CharacterIndex ||
                (long)cluster.CharacterIndex + cluster.CharacterLength > (long)line.CharacterIndex + line.CharacterLength)
            {
                throw new ArgumentOutOfRangeException(nameof(clusters), "Cluster ranges must be contained in their line's UTF-16 range.");
            }
        }

        foreach (DrawingTextLine line in _lines)
        {
            if (line.CharacterIndex < 0 || line.CharacterLength < 0 ||
                (long)line.CharacterIndex + line.CharacterLength > int.MaxValue ||
                !float.IsFinite(line.Top) || !float.IsFinite(line.Height) || line.Height < 0 ||
                !float.IsFinite(line.LeadingX) || !float.IsFinite(line.TrailingX))
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Lines need a valid UTF-16 range and finite caret geometry.");
            }
        }
    }

    /// <summary>Gets the font face.</summary>
    public IDrawingFontFace FontFace { get; }
    /// <summary>Gets the font size.</summary>
    public float FontSize { get; }
    /// <summary>Gets the immutable variation coordinates used to shape this run.</summary>
    public DrawingFontVariations Variations { get; }
    /// <summary>Gets positioned glyphs.</summary>
    public ReadOnlyMemory<DrawingPositionedGlyph> Glyphs => _glyphs;
    /// <summary>Gets UTF-16 clusters and their visual caret positions.</summary>
    public ReadOnlyMemory<DrawingTextCluster> Clusters => _clusters;
    /// <summary>Gets line ranges and their visual bounds.</summary>
    public ReadOnlyMemory<DrawingTextLine> Lines => _lines;

    /// <summary>Returns the nearest UTF-16 insertion index on the first line.</summary>
    public int CharIndexAt(float x)
    {
        if (!float.IsFinite(x))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The hit-test coordinate must be finite.");
        }
        return CharIndexAt(new Vector2(x, _lines.Length == 0 ? 0 : _lines[0].Top));
    }

    /// <summary>Returns the nearest UTF-16 insertion index to a point in the run.</summary>
    public int CharIndexAt(Vector2 point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(point), "Hit-test coordinates must be finite.");
        }
        if (_lines.Length == 0)
        {
            return 0;
        }

        int lineIndex = ClosestLine(point.Y);
        DrawingTextLine line = _lines[lineIndex];
        int bestIndex = line.CharacterIndex;
        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < _clusters.Length; i++)
        {
            DrawingTextCluster cluster = _clusters[i];
            if (cluster.LineIndex != lineIndex)
            {
                continue;
            }

            Consider(cluster.LeadingX, cluster.CharacterIndex);
            Consider(cluster.TrailingX, cluster.CharacterIndex + cluster.CharacterLength);
        }

        if (float.IsPositiveInfinity(bestDistance))
        {
            float leadingDistance = MathF.Abs(point.X - line.LeadingX);
            float trailingDistance = MathF.Abs(point.X - line.TrailingX);
            return leadingDistance <= trailingDistance
                ? line.CharacterIndex
                : line.CharacterIndex + line.CharacterLength;
        }

        return bestIndex;

        void Consider(float x, int index)
        {
            float distance = MathF.Abs(point.X - x);
            if (distance < bestDistance || distance == bestDistance && index > bestIndex)
            {
                bestDistance = distance;
                bestIndex = index;
            }
        }
    }

    /// <summary>Gets a zero-width caret rectangle for a UTF-16 insertion index.</summary>
    public DrawingRect GetCaretBounds(int characterIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characterIndex);
        if (_lines.Length == 0)
        {
            return default;
        }

        for (int i = 0; i < _clusters.Length; i++)
        {
            DrawingTextCluster cluster = _clusters[i];
            if (characterIndex == cluster.CharacterIndex)
            {
                return Caret(cluster.LeadingX, _lines[cluster.LineIndex]);
            }

            if (characterIndex > cluster.CharacterIndex &&
                characterIndex < cluster.CharacterIndex + cluster.CharacterLength)
            {
                return Caret(cluster.TrailingX, _lines[cluster.LineIndex]);
            }
        }

        int nearestLine = 0;
        int nearestDistance = int.MaxValue;
        for (int i = 0; i < _lines.Length; i++)
        {
            DrawingTextLine line = _lines[i];
            int start = line.CharacterIndex;
            int end = start + line.CharacterLength;
            if (characterIndex >= start && characterIndex <= end)
            {
                float x = characterIndex == start ? line.LeadingX : line.TrailingX;
                return Caret(x, line);
            }

            int distance = characterIndex < start ? start - characterIndex : characterIndex - end;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestLine = i;
            }
        }

        DrawingTextLine nearest = _lines[nearestLine];
        return characterIndex < nearest.CharacterIndex
            ? Caret(nearest.LeadingX, nearest)
            : Caret(nearest.TrailingX, nearest);
    }

    /// <summary>
    /// Writes visual selection rectangles for the UTF-16 range and returns the total required count.
    /// Insufficient destination space is allowed; only rectangles that fit are written.
    /// </summary>
    public int GetSelectionRects(int characterIndex, int characterLength, Span<DrawingRect> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characterIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(characterLength);
        if (characterLength == 0 || _clusters.Length == 0)
        {
            return 0;
        }

        long selectionEnd = (long)characterIndex + characterLength;
        int resultCount = 0;
        for (int lineIndex = 0; lineIndex < _lines.Length; lineIndex++)
        {
            DrawingTextLine line = _lines[lineIndex];
            float cursor = float.NegativeInfinity;
            while (TryGetNextSelectionInterval(lineIndex, characterIndex, selectionEnd, cursor, out float left, out float right))
            {
                float mergedRight = right;
                bool merged;
                do
                {
                    merged = false;
                    for (int i = 0; i < _clusters.Length; i++)
                    {
                        DrawingTextCluster cluster = _clusters[i];
                        if (!IsSelected(cluster, lineIndex, characterIndex, selectionEnd))
                        {
                            continue;
                        }

                        float clusterLeft = MathF.Min(cluster.LeadingX, cluster.TrailingX);
                        float clusterRight = MathF.Max(cluster.LeadingX, cluster.TrailingX);
                        if (clusterRight > clusterLeft && clusterLeft <= mergedRight && clusterRight > mergedRight)
                        {
                            mergedRight = clusterRight;
                            merged = true;
                        }
                    }
                }
                while (merged);

                if (resultCount < destination.Length)
                {
                    destination[resultCount] = new DrawingRect(left, line.Top, mergedRight - left, line.Height);
                }
                resultCount++;
                cursor = mergedRight;
            }
        }

        return resultCount;

        bool TryGetNextSelectionInterval(int lineIndex, int selectionStart, long selectionEnd, float cursorX, out float left, out float right)
        {
            left = float.PositiveInfinity;
            right = 0;
            for (int i = 0; i < _clusters.Length; i++)
            {
                DrawingTextCluster cluster = _clusters[i];
                if (!IsSelected(cluster, lineIndex, selectionStart, selectionEnd))
                {
                    continue;
                }

                float candidateLeft = MathF.Min(cluster.LeadingX, cluster.TrailingX);
                float candidateRight = MathF.Max(cluster.LeadingX, cluster.TrailingX);
                if (candidateRight <= candidateLeft || candidateLeft <= cursorX)
                {
                    continue;
                }

                if (candidateLeft < left)
                {
                    left = candidateLeft;
                    right = candidateRight;
                }
            }

            return !float.IsPositiveInfinity(left);
        }
    }

    private int ClosestLine(float y)
    {
        int closest = 0;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < _lines.Length; i++)
        {
            DrawingTextLine line = _lines[i];
            float candidate = y < line.Top ? line.Top - y : y > line.Top + line.Height ? y - (line.Top + line.Height) : 0;
            if (candidate < distance)
            {
                closest = i;
                distance = candidate;
            }
        }
        return closest;
    }

    private static bool IsSelected(DrawingTextCluster cluster, int lineIndex, int start, long end) =>
        cluster.LineIndex == lineIndex && cluster.CharacterIndex < end &&
        (long)cluster.CharacterIndex + cluster.CharacterLength > start;

    private static DrawingRect Caret(float x, DrawingTextLine line) => new(x, line.Top, 0, line.Height);
}
