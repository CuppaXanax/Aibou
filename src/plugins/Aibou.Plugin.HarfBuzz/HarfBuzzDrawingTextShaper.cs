using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using HarfBuzzSharp;
using Aibou.Drawing;
using OneFont;
using HbBuffer = HarfBuzzSharp.Buffer;
using HbDirection = HarfBuzzSharp.Direction;
using HbFace = HarfBuzzSharp.Face;
using HbFont = HarfBuzzSharp.Font;

namespace Aibou.Plugin.HarfBuzz;

/// <summary>OpenType text shaping backed by HarfBuzz with grapheme-safe wrapping and mixed-direction runs.</summary>
/// <remarks>
/// Provide an <see cref="IDrawingOpenTypeFontFace"/> or a <see cref="DrawingFontFallbackChain"/> containing
/// faces that expose the optional OpenType source contract.
/// The plugin is separate from Aibou.Drawing so applications that use only the portable basic shaper do not load
/// native dependencies. Its native assets include Windows, Linux, macOS, and WebAssembly builds.
/// </remarks>
public sealed class HarfBuzzDrawingTextShaper : IDrawingBidiTextShaper, IDisposable
{
    private const int RunCacheCapacity = 8;
    private const int MaxCachedRunLength = 4096;
    private readonly Dictionary<IDrawingFontFace, CachedFace> _faces = new(ReferenceEqualityComparer.Instance);
    private readonly CachedRun?[] _runCache = new CachedRun?[RunCacheCapacity];
    private readonly object _faceLock = new();
    private long _cacheAge;
    private bool _disposed;

    /// <inheritdoc />
    public DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style)
    {
        ValidateStyle(style);
        lock (_faceLock)
        {
            ThrowIfDisposed();
            return GetOrShapeCached(text, style);
        }
    }

    private DrawingGlyphRun ShapeCore(ReadOnlySpan<char> text, in DrawingTextStyle style)
    {
        List<DrawingPositionedGlyph> glyphs = [];
        List<DrawingTextCluster> clusters = [];
        float ascent = style.FontFace.Ascent * style.FontSize / style.FontFace.UnitsPerEm;
        float descent = style.FontFace.Descent * style.FontSize / style.FontFace.UnitsPerEm;
        float lineAdvance = style.LineHeight > 0
            ? style.LineHeight
            : (style.FontFace.Ascent - style.FontFace.Descent + style.FontFace.LineGap) *
                style.FontSize / style.FontFace.UnitsPerEm;
        byte[] bidiLevels = ArrayPool<byte>.Shared.Rent(Math.Max(1, text.Length));
        try
        {
            List<LineRange> ranges = BreakLines(text, style, style.MaxWidth, bidiLevels);
            DrawingTextLine[] lines = new DrawingTextLine[ranges.Count];
            for (int lineIndex = 0; lineIndex < ranges.Count; lineIndex++)
            {
                LineRange range = ranges[lineIndex];
                ReadOnlySpan<char> lineText = text[range.Start..range.End];
                ReadOnlySpan<byte> paragraphLevels = bidiLevels.AsSpan(range.ParagraphStart, range.ParagraphLength);
                List<ShapedSegment> segments = ShapeSegments(lineText, range.Start,
                    range.Start - range.ParagraphStart, paragraphLevels, range.ParagraphLevel, style);
                float width = 0;
                foreach (ShapedSegment segment in segments)
                {
                    width += segment.Width;
                }
                float x = GetAlignmentOffset(style.Alignment, style.MaxWidth, width);
                bool baseRtl = (range.ParagraphLevel & 1) != 0;
                float lineStartX = baseRtl ? x + width : x;
                float lineEndX = baseRtl ? x : x + width;
                float baseline = lineIndex * lineAdvance;

                foreach (ShapedSegment segment in segments)
                {
                    PlaceSegment(segment, x, baseline, lineIndex, style, glyphs, clusters);
                    x += segment.Width;
                }

                lines[lineIndex] = new DrawingTextLine(range.Start, range.End - range.Start,
                    lineStartX, lineEndX, baseline - ascent, MathF.Max(0, ascent - descent));
            }

            return new DrawingGlyphRun(style.FontFace, style.FontSize, CollectionsMarshal.AsSpan(glyphs),
                CollectionsMarshal.AsSpan(clusters), lines, style.Variations);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bidiLevels);
        }
    }

    /// <inheritdoc />
    public DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity)
    {
        ValidateStyle(style);
        float widthLimit = float.IsPositiveInfinity(maxWidth) ? style.MaxWidth : maxWidth;
        DrawingTextStyle effective = widthLimit.Equals(style.MaxWidth)
            ? style
            : style with { MaxWidth = widthLimit };
        lock (_faceLock)
        {
            ThrowIfDisposed();
            DrawingGlyphRun run = GetOrShapeCached(text, effective);
            int cachedIndex = FindCachedRun(text, effective);
            CachedRun? cached = cachedIndex >= 0 ? _runCache[cachedIndex] : null;
            if (cached is not null && cached.HasMetrics)
            {
                return cached.Metrics;
            }

            DrawingTextMetrics metrics = CreateMetrics(run, style);
            if (cached is not null)
            {
                cached.Metrics = metrics;
                cached.HasMetrics = true;
            }
            return metrics;
        }
    }

    private static DrawingTextMetrics CreateMetrics(DrawingGlyphRun run, in DrawingTextStyle style)
    {
        float width = 0;
        foreach (DrawingTextLine line in run.Lines.Span)
        {
            width = MathF.Max(width, MathF.Abs(line.TrailingX - line.LeadingX));
        }

        float ascent = style.FontFace.Ascent * style.FontSize / style.FontFace.UnitsPerEm;
        float descent = style.FontFace.Descent * style.FontSize / style.FontFace.UnitsPerEm;
        float lineHeight = style.LineHeight > 0
            ? style.LineHeight
            : (style.FontFace.Ascent - style.FontFace.Descent + style.FontFace.LineGap) *
                style.FontSize / style.FontFace.UnitsPerEm;
        int lineCount = run.Lines.Length;
        float height = lineCount == 0 ? 0 : ascent - descent + (lineCount - 1) * lineHeight;
        return new DrawingTextMetrics(width, height, ascent, lineCount);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_faceLock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            foreach (CachedFace face in _faces.Values)
            {
                face.Dispose();
            }
            _faces.Clear();
            Array.Clear(_runCache);
        }
    }

    private DrawingGlyphRun GetOrShapeCached(ReadOnlySpan<char> text, in DrawingTextStyle style)
    {
        int cachedIndex = FindCachedRun(text, style);
        if (cachedIndex >= 0)
        {
            CachedRun? cached = _runCache[cachedIndex];
            if (cached is not null)
            {
                cached.Age = ++_cacheAge;
                return cached.Run;
            }
        }

        DrawingGlyphRun run = ShapeCore(text, style);
        if (text.Length <= MaxCachedRunLength)
        {
            int target = FindCacheSlot();
            _runCache[target] = new CachedRun(text.ToArray(), style, run, ++_cacheAge);
        }
        return run;
    }

    private int FindCachedRun(ReadOnlySpan<char> text, in DrawingTextStyle style)
    {
        for (int i = 0; i < _runCache.Length; i++)
        {
            CachedRun? cached = _runCache[i];
            if (cached is not null && cached.Text.AsSpan().SequenceEqual(text) &&
                StylesEqual(cached.Style, style))
            {
                return i;
            }
        }
        return -1;
    }

    private int FindCacheSlot()
    {
        int oldestIndex = 0;
        long oldestAge = long.MaxValue;
        for (int i = 0; i < _runCache.Length; i++)
        {
            CachedRun? cached = _runCache[i];
            if (cached is null)
            {
                return i;
            }
            if (cached.Age < oldestAge)
            {
                oldestAge = cached.Age;
                oldestIndex = i;
            }
        }
        return oldestIndex;
    }

    private static bool StylesEqual(in DrawingTextStyle left, in DrawingTextStyle right) =>
        ReferenceEquals(left.FontFace, right.FontFace) &&
        left.FontSize.Equals(right.FontSize) &&
        left.Color.Equals(right.Color) &&
        left.LetterSpacing.Equals(right.LetterSpacing) &&
        left.LineHeight.Equals(right.LineHeight) &&
        left.Alignment == right.Alignment &&
        left.Direction == right.Direction &&
        left.Variations.Equals(right.Variations) &&
        left.MaxWidth.Equals(right.MaxWidth);

    private List<ShapedSegment> ShapeSegments(
        ReadOnlySpan<char> text,
        int sourceOffset,
        int paragraphOffset,
        ReadOnlySpan<byte> paragraphLevels,
        byte paragraphLevel,
        in DrawingTextStyle style)
    {
        List<TextElement> elements = DecodeElements(text);
        for (int i = 0; i < elements.Count; i++)
        {
            TextElement element = elements[i];
            element.Level = paragraphLevels[paragraphOffset + element.Start];
            elements[i] = element;
        }
        ApplyLineLevelReset(elements, paragraphLevel);
        ResolveScripts(elements);
        ResolveFaces(elements, style.FontFace);
        List<SegmentRange> ranges = [];
        for (int i = 0; i < elements.Count;)
        {
            TextElement first = elements[i];
            int end = i + 1;
            while (end < elements.Count &&
                elements[end].Level == first.Level &&
                elements[end].Script == first.Script &&
                elements[end].FaceIndex == first.FaceIndex)
            {
                end++;
            }
            ranges.Add(new SegmentRange(i, end, first.Level, first.Script, first.FaceIndex));
            i = end;
        }

        if (ranges.Count == 0)
        {
            return [];
        }

        byte[] levels = ArrayPool<byte>.Shared.Rent(ranges.Count);
        int[] visualOrder = ArrayPool<int>.Shared.Rent(ranges.Count);
        List<ShapedSegment> segments = new(ranges.Count);
        try
        {
            for (int i = 0; i < ranges.Count; i++)
            {
                levels[i] = ranges[i].Level;
            }
            OneFont.TextShaping.GetVisualOrder(levels.AsSpan(0, ranges.Count),
                visualOrder.AsSpan(0, ranges.Count));

            for (int visualIndex = 0; visualIndex < ranges.Count; visualIndex++)
            {
                SegmentRange range = ranges[visualOrder[visualIndex]];
                TextElement first = elements[range.FirstElement];
                TextElement last = elements[range.EndElement - 1];
                int start = first.Start;
                int end = last.Start + last.Length;
                IDrawingFontFace fontFace = GetFace(style.FontFace, range.FaceIndex);
                CachedFace cached = GetCachedFace(fontFace);
                segments.Add(ShapeSegment(text[start..end], sourceOffset + start, style,
                    fontFace, cached, range, elements));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(levels);
            ArrayPool<int>.Shared.Return(visualOrder);
        }
        return segments;
    }

    private static ShapedSegment ShapeSegment(
        ReadOnlySpan<char> text,
        int sourceOffset,
        in DrawingTextStyle style,
        IDrawingFontFace face,
        CachedFace cachedFace,
        SegmentRange range,
        List<TextElement> elements)
    {
        bool rightToLeft = (range.Level & 1) != 0;
        using HbFont font = new(cachedFace.Face);
        font.SetFunctionsOpenType();
        int unitsPerEm = Math.Max(1, (int)MathF.Round(face.UnitsPerEm));
        font.SetScale(unitsPerEm, unitsPerEm);
        if (style.Variations.Count > 0)
        {
            HarfBuzzSharp.Variation[] variations = new HarfBuzzSharp.Variation[style.Variations.Count];
            ReadOnlySpan<DrawingFontVariation> coordinates = style.Variations.Coordinates;
            for (int i = 0; i < coordinates.Length; i++)
            {
                variations[i] = new HarfBuzzSharp.Variation
                {
                    Tag = coordinates[i].AxisTag,
                    Value = coordinates[i].Value
                };
            }
            font.SetVariations(variations);
        }
        using HbBuffer buffer = new();
        buffer.AddUtf16(text);
        buffer.ClusterLevel = ClusterLevel.MonotoneGraphemes;
        buffer.Direction = rightToLeft ? HbDirection.RightToLeft : HbDirection.LeftToRight;
        buffer.Script = Script.Parse(range.Script);
        buffer.GuessSegmentProperties();
        font.Shape(buffer, Array.Empty<Feature>());

        ReadOnlySpan<GlyphInfo> infos = buffer.GetGlyphInfoSpan();
        ReadOnlySpan<GlyphPosition> positions = buffer.GetGlyphPositionSpan();
        float scale = style.FontSize / face.UnitsPerEm;
        int glyphCount = infos.Length;
        List<GlyphData> glyphs = new(glyphCount);
        List<ClusterData> clusterData = [];
        int segmentSourceStart = sourceOffset;
        int segmentSourceEnd = sourceOffset + text.Length;
        float width = 0;
        for (int i = 0; i < glyphCount;)
        {
            int cluster = checked((int)infos[i].Cluster);
            int groupEnd = i + 1;
            while (groupEnd < glyphCount && infos[groupEnd].Cluster == infos[i].Cluster)
            {
                groupEnd++;
            }

            float groupWidth = 0;
            for (int glyphIndex = i; glyphIndex < groupEnd; glyphIndex++)
            {
                groupWidth += MathF.Abs(positions[glyphIndex].XAdvance * scale);
            }
            clusterData.Add(new ClusterData(cluster, i, groupEnd, groupWidth));
            width += groupWidth;
            i = groupEnd;
        }

        if (clusterData.Count > 1)
        {
            width += style.LetterSpacing * (clusterData.Count - 1);
        }

        float cursor = rightToLeft ? width : 0;
        int elementStart = range.FirstElement;
        int elementEnd = range.EndElement;
        int segmentElementStart = elements[elementStart].Start;
        for (int groupIndex = 0; groupIndex < clusterData.Count; groupIndex++)
        {
            ClusterData group = clusterData[groupIndex];
            float groupStart = cursor;
            for (int glyphIndex = group.GlyphStart; glyphIndex < group.GlyphEnd; glyphIndex++)
            {
                GlyphInfo info = infos[glyphIndex];
                GlyphPosition position = positions[glyphIndex];
                float advance = MathF.Abs(position.XAdvance * scale);
                float glyphX = rightToLeft ? cursor - advance : cursor;
                glyphs.Add(new GlyphData(info.Codepoint, glyphX + position.XOffset * scale,
                    -position.YOffset * scale, face.GetGlyphMetrics(info.Codepoint, style.FontSize)));
                cursor += rightToLeft ? -advance : advance;
            }

            float groupEnd = cursor;
            int sourceStart = Math.Clamp(group.Cluster, 0, text.Length);
            int sourceClusterStart = elementStart;
            while (sourceClusterStart < elementEnd &&
                elements[sourceClusterStart].Start - segmentElementStart < sourceStart)
            {
                sourceClusterStart++;
            }
            if (sourceClusterStart >= elementEnd)
            {
                sourceClusterStart = elementEnd - 1;
            }
            int clusterStart = elements[sourceClusterStart].Start;
            int clusterEnd = elements[sourceClusterStart].Start + elements[sourceClusterStart].Length;
            int nextCluster = text.Length;
            foreach (ClusterData other in clusterData)
            {
                if (other.Cluster > group.Cluster && other.Cluster < nextCluster)
                {
                    nextCluster = checked((int)other.Cluster);
                }
            }
            for (int elementIndex = sourceClusterStart + 1; elementIndex < elementEnd; elementIndex++)
            {
                if (elements[elementIndex].Start - segmentElementStart >= nextCluster)
                {
                    break;
                }
                if (IsIsolateFormattingCharacter(elements[elementIndex].Character))
                {
                    break;
                }
                clusterEnd = elements[elementIndex].Start + elements[elementIndex].Length;
            }

            clusterData[groupIndex] = group with
            {
                SourceStart = segmentSourceStart + clusterStart - segmentElementStart,
                SourceEnd = segmentSourceStart + clusterEnd - segmentElementStart,
                Left = MathF.Min(groupStart, groupEnd),
                Right = MathF.Max(groupStart, groupEnd)
            };
            if (groupIndex + 1 < clusterData.Count)
            {
                cursor += rightToLeft ? -style.LetterSpacing : style.LetterSpacing;
            }
        }

        for (int elementIndex = elementStart; elementIndex < elementEnd; elementIndex++)
        {
            TextElement element = elements[elementIndex];
            int sourceStart = sourceOffset + element.Start - segmentElementStart;
            int sourceEnd = sourceStart + element.Length;
            bool represented = false;
            int previousIndex = -1;
            int nextIndex = -1;
            int previousEnd = int.MinValue;
            int nextStart = int.MaxValue;
            for (int i = 0; i < clusterData.Count; i++)
            {
                ClusterData cluster = clusterData[i];
                if (cluster.SourceStart <= sourceStart && cluster.SourceEnd >= sourceEnd)
                {
                    represented = true;
                    break;
                }
                if (cluster.SourceEnd <= sourceStart && cluster.SourceEnd > previousEnd)
                {
                    previousEnd = cluster.SourceEnd;
                    previousIndex = i;
                }
                if (cluster.SourceStart >= sourceEnd && cluster.SourceStart < nextStart)
                {
                    nextStart = cluster.SourceStart;
                    nextIndex = i;
                }
            }
            if (represented)
            {
                continue;
            }

            float position = 0;
            int insertAt = clusterData.Count;
            if (nextIndex >= 0)
            {
                ClusterData next = clusterData[nextIndex];
                position = rightToLeft ? next.Right : next.Left;
                insertAt = rightToLeft ? nextIndex + 1 : nextIndex;
            }
            else if (previousIndex >= 0)
            {
                ClusterData previous = clusterData[previousIndex];
                position = rightToLeft ? previous.Left : previous.Right;
                insertAt = rightToLeft ? previousIndex : previousIndex + 1;
            }
            clusterData.Insert(insertAt, new ClusterData(0, 0, 0, 0,
                sourceStart, sourceEnd, position, position));
        }

        return new ShapedSegment(glyphs, clusterData, width, rightToLeft, sourceOffset, segmentSourceEnd,
            range.FaceIndex);
    }

    private static void PlaceSegment(
        ShapedSegment segment,
        float originX,
        float baseline,
        int lineIndex,
        in DrawingTextStyle style,
        List<DrawingPositionedGlyph> glyphs,
        List<DrawingTextCluster> clusters)
    {
        float origin = segment.RightToLeft ? originX + segment.Width : originX;
        foreach (GlyphData glyph in segment.Glyphs)
        {
            uint id = glyph.GlyphId;
            if (style.FontFace is DrawingFontFallbackChain)
            {
                id = ((uint)(segment.FaceIndex + 1) << 24) | (id & 0x00ffffff);
            }
            Vector2 position = new(origin + glyph.X, baseline + glyph.Y);
            if (glyph.GlyphId != 0)
            {
                IDrawingFontFace face = style.FontFace is DrawingFontFallbackChain chain
                    ? chain.GetFace(segment.FaceIndex)
                    : style.FontFace;
                DrawingGlyphMetrics metrics = face is IDrawingVariableFontFace variable
                    ? variable.GetGlyphMetrics(glyph.GlyphId, style.FontSize, style.Variations)
                    : face.GetGlyphMetrics(glyph.GlyphId, style.FontSize);
                glyphs.Add(new DrawingPositionedGlyph(id, position, metrics));
            }
        }

        foreach (ClusterData cluster in segment.Clusters)
        {
            float left = originX + cluster.Left;
            float right = originX + cluster.Right;
            clusters.Add(new DrawingTextCluster(cluster.SourceStart, Math.Max(1, cluster.SourceEnd - cluster.SourceStart),
                lineIndex, segment.RightToLeft ? right : left, segment.RightToLeft ? left : right));
        }
    }

    private static List<LineRange> BreakLines(
        ReadOnlySpan<char> text,
        in DrawingTextStyle style,
        float maxWidth,
        byte[] bidiLevels)
    {
        List<LineRange> result = [];
        LineBreakOpportunity[] opportunities = ArrayPool<LineBreakOpportunity>.Shared.Rent(text.Length + 1);
        try
        {
            TextSegmentation.GetLineBreakOpportunities(text, opportunities.AsSpan(0, text.Length + 1));
            int paragraphStart = 0;
            int index = 0;
            while (index < text.Length)
            {
                if (!TryGetParagraphSeparatorLength(text[index..], out int separatorLength))
                {
                    index++;
                    continue;
                }

                AddParagraphLines(text, paragraphStart, index, opportunities, style, maxWidth, bidiLevels, result);
                index += separatorLength;
                paragraphStart = index;
            }

            AddParagraphLines(text, paragraphStart, text.Length, opportunities, style, maxWidth, bidiLevels, result);
        }
        finally
        {
            ArrayPool<LineBreakOpportunity>.Shared.Return(opportunities);
        }

        return result;
    }

    private static void AddParagraphLines(
        ReadOnlySpan<char> text,
        int paragraphStart,
        int paragraphEnd,
        LineBreakOpportunity[] opportunities,
        in DrawingTextStyle style,
        float maxWidth,
        byte[] bidiLevels,
        List<LineRange> result)
    {
        ReadOnlySpan<char> paragraph = text[paragraphStart..paragraphEnd];
        OneFont.TextDirection direction = style.Direction switch
        {
            DrawingTextDirection.LeftToRight => OneFont.TextDirection.LeftToRight,
            DrawingTextDirection.RightToLeft => OneFont.TextDirection.RightToLeft,
            _ => OneFont.TextDirection.Auto
        };
        OneFont.TextShaping.GetBidiLevels(paragraph, direction,
            bidiLevels.AsSpan(paragraphStart, paragraph.Length), out int paragraphLevel);

        List<TextElement> elements = DecodeElements(paragraph);
        if (elements.Count == 0)
        {
            result.Add(new LineRange(paragraphStart, paragraphEnd, paragraphStart,
                paragraph.Length, (byte)paragraphLevel));
            return;
        }

        int lineStart = paragraphStart;
        float width = 0;
        int lastBreak = -1;
        float widthAtLastBreak = 0;
        bool endedWithMandatoryBreak = false;
        foreach (TextElement element in elements)
        {
            int elementEnd = paragraphStart + element.Start + element.Length;
            width += EstimateAdvance(element, style);

            if (opportunities[elementEnd] == LineBreakOpportunity.Mandatory)
            {
                int lineEnd = TryGetHardLineSeparatorStart(text, elementEnd, paragraphStart, out int breakStart)
                    ? breakStart
                    : elementEnd;
                result.Add(new LineRange(lineStart, lineEnd, paragraphStart,
                    paragraph.Length, (byte)paragraphLevel));
                lineStart = elementEnd;
                width = 0;
                lastBreak = -1;
                widthAtLastBreak = 0;
                endedWithMandatoryBreak = lineEnd < elementEnd;
                continue;
            }

            endedWithMandatoryBreak = false;
            int previousBreak = lastBreak;
            float widthAtPreviousBreak = widthAtLastBreak;
            if (opportunities[elementEnd] == LineBreakOpportunity.Allowed)
            {
                lastBreak = elementEnd;
                widthAtLastBreak = width;
            }

            if (float.IsFinite(maxWidth) && maxWidth > 0 && width > maxWidth)
            {
                int breakAt = previousBreak > lineStart ? previousBreak : lastBreak;
                float widthAtBreak = previousBreak > lineStart ? widthAtPreviousBreak : widthAtLastBreak;
                if (breakAt > lineStart)
                {
                    result.Add(new LineRange(lineStart, breakAt, paragraphStart,
                        paragraph.Length, (byte)paragraphLevel));
                    lineStart = breakAt;
                    width -= widthAtBreak;
                    if (lastBreak > breakAt)
                    {
                        widthAtLastBreak -= widthAtBreak;
                    }
                    else
                    {
                        lastBreak = -1;
                        widthAtLastBreak = 0;
                    }
                }
            }
        }

        if (lineStart < paragraphEnd || result.Count == 0 || endedWithMandatoryBreak)
        {
            result.Add(new LineRange(lineStart, paragraphEnd, paragraphStart,
                paragraph.Length, (byte)paragraphLevel));
        }
    }

    private static bool TryGetParagraphSeparatorLength(ReadOnlySpan<char> text, out int length)
    {
        length = text[0] switch
        {
            '\r' when text.Length > 1 && text[1] == '\n' => 2,
            '\r' or '\n' or '\u0085' or '\u2029' or '\u001c' or '\u001d' or '\u001e' => 1,
            _ => 0
        };
        return length != 0;
    }

    private static bool TryGetHardLineSeparatorStart(
        ReadOnlySpan<char> text,
        int end,
        int minimumStart,
        out int start)
    {
        start = end;
        if (end <= minimumStart)
        {
            return false;
        }

        int last = text[end - 1];
        if (last is '\u000b' or '\u000c' or '\u2028')
        {
            start = end - 1;
            return true;
        }

        if (last == '\n' && end - 2 >= minimumStart && text[end - 2] == '\r')
        {
            start = end - 2;
            return true;
        }

        return false;
    }

    private static float EstimateAdvance(TextElement element, in DrawingTextStyle style)
    {
        IDrawingFontFace fontFace = GetFaceForElement(style.FontFace, element);
        float total = 0;
        int index = 0;
        while (index < element.Text.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf16(element.Text.AsSpan(index),
                out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }
            if (!Rune.IsWhiteSpace(rune) && fontFace.TryGetGlyphId(rune.Value, out uint glyphId))
            {
                total += fontFace.GetGlyphMetrics(glyphId, style.FontSize).Advance;
            }
            index += consumed;
        }
        return total + style.LetterSpacing;
    }

    private static List<TextElement> DecodeElements(ReadOnlySpan<char> text)
    {
        List<TextElement> result = [];
        int index = 0;
        while (index < text.Length)
        {
            int length = StringInfo.GetNextTextElementLength(text[index..]);
            OperationStatus status = Rune.DecodeFromUtf16(text[index..], out Rune rune, out _);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
            }
            result.Add(new TextElement(index, length, rune.Value, text[index..(index + length)].ToString()));
            index += length;
        }
        return result;
    }

    private static void ApplyLineLevelReset(List<TextElement> elements, byte paragraphLevel)
    {
        for (int i = 0; i < elements.Count; i++)
        {
            TextElement element = elements[i];
            if (IsBidiSegmentSeparator(element.Character))
            {
                element.Level = paragraphLevel;
                elements[i] = element;
                for (int j = i - 1; j >= 0 && IsBidiWhitespace(elements[j].Character); j--)
                {
                    TextElement whitespace = elements[j];
                    whitespace.Level = paragraphLevel;
                    elements[j] = whitespace;
                }
            }
        }

        for (int i = elements.Count - 1; i >= 0; i--)
        {
            TextElement element = elements[i];
            if (!IsBidiWhitespace(element.Character) && !IsIsolateFormattingCharacter(element.Character))
            {
                break;
            }
            element.Level = paragraphLevel;
            elements[i] = element;
        }
    }

    private static bool IsBidiWhitespace(int codePoint) =>
        codePoint is 0x20 or 0x1680 or >= 0x2000 and <= 0x200a or 0x2028 or 0x205f or 0x3000;

    private static bool IsBidiSegmentSeparator(int codePoint) =>
        codePoint is 0x09 or 0x0b or 0x1f;

    private static bool IsIsolateFormattingCharacter(int codePoint) =>
        codePoint is 0x2066 or 0x2067 or 0x2068 or 0x2069;

    private static void ResolveFaces(List<TextElement> elements, IDrawingFontFace root)
    {
        foreach (int i in Enumerable.Range(0, elements.Count))
        {
            TextElement element = elements[i];
            element.FaceIndex = FindFaceIndex(root, element);
            elements[i] = element;
        }
    }

    private static int FindFaceIndex(IDrawingFontFace root, TextElement element)
    {
        int count = root is DrawingFontFallbackChain chain ? chain.FaceCount : 1;
        for (int faceIndex = 0; faceIndex < count; faceIndex++)
        {
            IDrawingFontFace face = root is DrawingFontFallbackChain fallback ? fallback.GetFace(faceIndex) : root;
            bool hasBase = false;
            bool hasMissing = false;
            int index = 0;
            while (index < element.Text.Length)
            {
                OperationStatus status = Rune.DecodeFromUtf16(element.Text.AsSpan(index),
                    out Rune rune, out int consumed);
                if (status != OperationStatus.Done)
                {
                    rune = Rune.ReplacementChar;
                    consumed = 1;
                }
                if (!IsCombiningOrFormat(rune) && !Rune.IsWhiteSpace(rune))
                {
                    hasBase = true;
                    hasMissing |= !face.TryGetGlyphId(rune.Value, out uint glyphId) || glyphId == 0;
                }
                index += consumed;
            }
            if (hasBase && !hasMissing)
            {
                return faceIndex;
            }
        }
        return 0;
    }

    private static IDrawingFontFace GetFaceForElement(IDrawingFontFace root, TextElement element)
    {
        int index = FindFaceIndex(root, element);
        return GetFace(root, index);
    }

    private static IDrawingFontFace GetFace(IDrawingFontFace root, int faceIndex) =>
        root is DrawingFontFallbackChain chain ? chain.GetFace(faceIndex) : root;

    private CachedFace GetCachedFace(IDrawingFontFace face)
    {
        lock (_faceLock)
        {
            if (_faces.TryGetValue(face, out CachedFace? cached))
            {
                return cached;
            }
            if (face is not IDrawingOpenTypeFontFace openType)
            {
                throw new NotSupportedException($"HarfBuzz shaping requires a TrueType/OpenType font face; '{face.FamilyName}' cannot provide its font tables.");
            }
            ReadOnlyMemory<byte> openTypeData = openType.OpenTypeData;
            ValidateOpenTypeSource(openTypeData.Span, openType.FaceIndex);
            CachedFace created = new(openTypeData.ToArray(), openType.FaceIndex);
            _faces.Add(face, created);
            return created;
        }
    }

    private static void ValidateOpenTypeSource(ReadOnlySpan<byte> data, int faceIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);
        if (data.Length < 12)
        {
            throw new InvalidDataException("OpenType source data is truncated.");
        }

        int faceOffset = 0;
        if (BinaryPrimitives.ReadUInt32BigEndian(data) == 0x74746366)
        {
            uint faceCount = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            if (faceCount == 0 || faceCount > (uint)((data.Length - 12) / 4) || (uint)faceIndex >= faceCount)
            {
                throw new ArgumentOutOfRangeException(nameof(faceIndex));
            }

            uint offset = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(12 + faceIndex * 4, 4));
            if (offset > data.Length - 12)
            {
                throw new InvalidDataException("The selected OpenType collection face is outside the font data.");
            }
            faceOffset = (int)offset;
        }
        else if (faceIndex != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(faceIndex), "A standalone OpenType font has only face index zero.");
        }

        uint signature = BinaryPrimitives.ReadUInt32BigEndian(data[faceOffset..]);
        if (signature is not (0x00010000 or 0x4f54544f or 0x74727565 or 0x74797031))
        {
            throw new InvalidDataException("The OpenType source has an unsupported sfnt signature.");
        }
    }

    private static void ResolveScripts(List<TextElement> elements)
    {
        string previous = "Latn";
        for (int i = 0; i < elements.Count; i++)
        {
            string script = GetScript(elements[i].Character);
            if (script == "Zyyy")
            {
                script = previous;
            }
            else
            {
                previous = script;
            }
            TextElement element = elements[i];
            element.Script = script;
            elements[i] = element;
        }
    }

    private static string GetScript(int codePoint) => codePoint switch
    {
        >= 0x590 and <= 0x5ff => "Hebr",
        >= 0x600 and <= 0x8ff or >= 0xfb50 and <= 0xfdff or >= 0xfe70 and <= 0xfeff => "Arab",
        >= 0x900 and <= 0x97f => "Deva",
        >= 0x3040 and <= 0x309f => "Hira",
        >= 0x30a0 and <= 0x30ff => "Kana",
        >= 0x3400 and <= 0x9fff or >= 0xf900 and <= 0xfaff or >= 0x20000 and <= 0x2ffff => "Hani",
        >= 0xac00 and <= 0xd7af => "Hang",
        >= 0x0370 and <= 0x03ff => "Grek",
        >= 0x0400 and <= 0x052f => "Cyrl",
        >= 0x41 and <= 0x5a or >= 0x61 and <= 0x7a or >= 0xc0 and <= 0x24f => "Latn",
        _ => "Zyyy"
    };

    private static bool IsCombiningOrFormat(Rune rune)
    {
        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or
            UnicodeCategory.EnclosingMark or UnicodeCategory.Format;
    }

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
        if (!float.IsFinite(style.FontSize) || style.FontFace.UnitsPerEm <= 0 ||
            !float.IsFinite(style.LetterSpacing) || style.LineHeight < 0 ||
            style.Direction < DrawingTextDirection.Auto || style.Direction > DrawingTextDirection.RightToLeft)
        {
            throw new ArgumentOutOfRangeException(nameof(style), "Font metrics and text layout settings must be finite and valid.");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class CachedFace : IDisposable
    {
        private readonly Blob _blob;
        private readonly GCHandle _fontData;

        public CachedFace(byte[] data, int faceIndex)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);
            GCHandle fontData = GCHandle.Alloc(data, GCHandleType.Pinned);
            Blob blob;
            try
            {
                blob = new Blob(fontData.AddrOfPinnedObject(), data.Length, MemoryMode.ReadOnly);
            }
            catch
            {
                fontData.Free();
                throw;
            }

            try
            {
                Face = new HbFace(blob, faceIndex);
            }
            catch
            {
                blob.Dispose();
                fontData.Free();
                throw;
            }

            _fontData = fontData;
            _blob = blob;
        }

        public HbFace Face { get; }
        public void Dispose()
        {
            Face.Dispose();
            _blob.Dispose();
            _fontData.Free();
        }
    }

    private struct TextElement(int start, int length, int character, string text)
    {
        public int Start = start;
        public int Length = length;
        public int Character = character;
        public string Text = text;
        public byte Level;
        public string Script = "Latn";
        public int FaceIndex;
    }
    private readonly record struct LineRange(
        int Start,
        int End,
        int ParagraphStart,
        int ParagraphLength,
        byte ParagraphLevel);
    private readonly record struct SegmentRange(int FirstElement, int EndElement, byte Level, string Script, int FaceIndex);
    private readonly record struct GlyphData(uint GlyphId, float X, float Y, DrawingGlyphMetrics Metrics);
    private readonly record struct ClusterData(
        int Cluster,
        int GlyphStart,
        int GlyphEnd,
        float Width,
        int SourceStart = 0,
        int SourceEnd = 0,
        float Left = 0,
        float Right = 0);
    private sealed record ShapedSegment(
        List<GlyphData> Glyphs,
        List<ClusterData> Clusters,
        float Width,
        bool RightToLeft,
        int SourceStart,
        int SourceEnd,
        int FaceIndex);
    private sealed class CachedRun(char[] text, DrawingTextStyle style, DrawingGlyphRun run, long age)
    {
        public char[] Text { get; } = text;
        public DrawingTextStyle Style { get; } = style;
        public DrawingGlyphRun Run { get; } = run;
        public long Age { get; set; } = age;
        public DrawingTextMetrics Metrics { get; set; }
        public bool HasMetrics { get; set; }
    }
}
