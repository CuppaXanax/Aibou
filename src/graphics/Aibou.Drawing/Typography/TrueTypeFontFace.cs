using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Aibou.Drawing;

/// <summary>A portable managed TrueType outline font face.</summary>
public sealed class TrueTypeFontFace : IDrawingOpenTypeFontFace, IDrawingKerningFontFace, IDisposable
{
    private readonly byte[] _data;
    private readonly Dictionary<uint, Table> _tables = [];
    private readonly uint[] _glyphOffsets;
    private readonly HorizontalMetric[] _metrics;
    private readonly Cmap[] _cmaps;
    private readonly Dictionary<uint, short> _kerning = [];
    private readonly int _glyphCount;
    private readonly int _numberOfMetrics;
    private bool _disposed;

    /// <summary>Loads a font from an in-memory TrueType/OpenType byte sequence.</summary>
    public TrueTypeFontFace(ReadOnlySpan<byte> data)
    {
        _data = data.ToArray();
        if (_data.Length < 12)
        {
            throw new ArgumentException("The font data is truncated.", nameof(data));
        }

        int tableCount = U16(4);
        Require(12, checked(tableCount * 16));
        for (int i = 0; i < tableCount; i++)
        {
            int record = 12 + i * 16;
            uint tag = U32(record);
            uint offset = U32(record + 8);
            uint length = U32(record + 12);
            if (offset > int.MaxValue || length > int.MaxValue || (long)offset + length > _data.Length)
            {
                throw new ArgumentException("A font table extends beyond the provided data.", nameof(data));
            }

            _tables[tag] = new Table((int)offset, (int)length);
        }

        Table head = GetTable("head");
        Table hhea = GetTable("hhea");
        Table maxp = GetTable("maxp");
        UnitsPerEm = U16(head.Offset + 18);
        if (UnitsPerEm < 16)
        {
            throw new ArgumentException("The font has an invalid units-per-em value.", nameof(data));
        }

        Ascent = I16(hhea.Offset + 4);
        Descent = I16(hhea.Offset + 6);
        LineGap = I16(hhea.Offset + 8);
        _glyphCount = U16(maxp.Offset + 4);
        _numberOfMetrics = U16(hhea.Offset + 34);
        if (_glyphCount == 0 || _numberOfMetrics == 0 || _numberOfMetrics > _glyphCount)
        {
            throw new ArgumentException("The font has invalid glyph metrics.", nameof(data));
        }

        Table hmtx = GetTable("hmtx");
        _metrics = new HorizontalMetric[_glyphCount];
        Require(hmtx.Offset, checked(_numberOfMetrics * 4 + (_glyphCount - _numberOfMetrics) * 2));
        ushort lastAdvance = 0;
        short lastBearing = 0;
        for (int i = 0; i < _glyphCount; i++)
        {
            if (i < _numberOfMetrics)
            {
                lastAdvance = U16(hmtx.Offset + i * 4);
                lastBearing = I16(hmtx.Offset + i * 4 + 2);
            }
            else
            {
                lastBearing = I16(hmtx.Offset + _numberOfMetrics * 4 + (i - _numberOfMetrics) * 2);
            }
            _metrics[i] = new HorizontalMetric(lastAdvance, lastBearing);
        }

        Table loca = GetTable("loca");
        Table glyf = GetTable("glyf");
        bool longOffsets = I16(head.Offset + 50) == 1;
        _glyphOffsets = new uint[_glyphCount + 1];
        Require(loca.Offset, checked((_glyphCount + 1) * (longOffsets ? 4 : 2)));
        for (int i = 0; i < _glyphOffsets.Length; i++)
        {
            _glyphOffsets[i] = longOffsets ? U32(loca.Offset + i * 4) : (uint)(U16(loca.Offset + i * 2) * 2);
        }

        for (int i = 0; i < _glyphOffsets.Length; i++)
        {
            if (_glyphOffsets[i] > glyf.Length || i > 0 && _glyphOffsets[i] < _glyphOffsets[i - 1])
            {
                throw new ArgumentException("The glyph location table is invalid.", nameof(data));
            }
        }

        _cmaps = ReadCmaps();
        FamilyName = ReadFamilyName();
        ReadKerning();
    }

    /// <summary>Loads a font from a readable stream without retaining the stream.</summary>
    public TrueTypeFontFace(Stream stream)
        : this(ReadStream(stream))
    {
    }

    /// <inheritdoc />
    public string FamilyName { get; }
    /// <inheritdoc />
    public float UnitsPerEm { get; }
    /// <inheritdoc />
    public float Ascent { get; }
    /// <inheritdoc />
    public float Descent { get; }
    /// <inheritdoc />
    public float LineGap { get; }
    /// <inheritdoc />
    public ReadOnlyMemory<byte> OpenTypeData
    {
        get
        {
            ThrowIfDisposed();
            return _data;
        }
    }
    /// <inheritdoc />
    public int FaceIndex => 0;

    /// <summary>Copies the original OpenType font bytes for use by an optional shaping engine.</summary>
    /// <remarks>The returned array is independent of this face and can be retained by the caller.</remarks>
    public byte[] CopyFontData()
    {
        ThrowIfDisposed();
        return (byte[])_data.Clone();
    }

    /// <inheritdoc />
    public bool TryGetGlyphId(int codePoint, out uint glyphId)
    {
        ThrowIfDisposed();
        glyphId = 0;
        if ((uint)codePoint > 0x10ffff)
        {
            return false;
        }

        foreach (Cmap cmap in _cmaps)
        {
            uint candidate;
            if (cmap.Format == 12 && TryMap12(cmap, (uint)codePoint, out candidate) && candidate != 0)
            {
                glyphId = candidate;
                return true;
            }
            if (cmap.Format == 4 && codePoint <= 0xffff && TryMap4(cmap, (ushort)codePoint, out candidate) && candidate != 0)
            {
                glyphId = candidate;
                return true;
            }
        }
        return false;
    }

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize)
    {
        ThrowIfDisposed();
        if (glyphId >= _glyphCount)
        {
            return default;
        }

        float scale = fontSize / UnitsPerEm;
        HorizontalMetric metric = _metrics[glyphId];
        (short xMin, short yMin, short xMax, short yMax) = GetBounds((int)glyphId);
        DrawingRect bounds = new(xMin * scale, -yMax * scale, (xMax - xMin) * scale, (yMax - yMin) * scale);
        return new DrawingGlyphMetrics(metric.Advance * scale, new Vector2(metric.Bearing * scale, -yMax * scale), bounds);
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(builder);
        if (glyphId >= _glyphCount || !float.IsFinite(fontSize) || fontSize <= 0)
        {
            return false;
        }

        builder.Reset();
        builder.FillRule = DrawingFillRule.NonZero;
        List<GlyphPoint> points = [];
        List<int> ends = [];
        int componentCount = 0, pointCount = 0;
        if (!ReadGlyph((int)glyphId, points, ends, 0, Matrix2.Identity, Vector2.Zero, ref componentCount, ref pointCount) || points.Count == 0)
        {
            return false;
        }

        float scale = fontSize / UnitsPerEm;
        int start = 0;
        foreach (int end in ends)
        {
            EmitContour(points, start, end, scale, builder);
            start = end + 1;
        }
        return true;
    }

    /// <inheritdoc />
    public float GetKerning(uint leftGlyphId, uint rightGlyphId, float fontSize)
    {
        ThrowIfDisposed();
        uint key = (leftGlyphId << 16) | (rightGlyphId & 0xffff);
        return _kerning.TryGetValue(key, out short value) ? value * fontSize / UnitsPerEm : 0;
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    private bool ReadGlyph(int glyphId, List<GlyphPoint> output, List<int> ends, int depth, Matrix2 transform, Vector2 translation, ref int componentCount, ref int pointCount)
    {
        if (depth > 16)
        {
            return false;
        }

        Table glyf = GetTable("glyf");
        uint startOffset = _glyphOffsets[glyphId], endOffset = _glyphOffsets[glyphId + 1];
        if (endOffset <= startOffset)
        {
            return true;
        }

        int start = checked(glyf.Offset + (int)startOffset);
        int end = checked(glyf.Offset + (int)endOffset);
        if (end - start < 10)
        {
            return false;
        }

        short contourCount = I16(start);
        if (contourCount >= 0)
        {
            if (contourCount == 0)
            {
                return true;
            }

            int cursor = start + 10;
            RequireWithin(cursor, contourCount * 2 + 2, end);
            int[] contourEnds = new int[contourCount];
            int previousEnd = -1;
            for (int i = 0; i < contourCount; i++)
            {
                contourEnds[i] = U16(cursor + i * 2);
                if (contourEnds[i] < previousEnd)
                {
                    return false;
                }

                previousEnd = contourEnds[i];
            }
            cursor += contourCount * 2;
            int glyphPointCount = contourEnds[^1] + 1;
            if (glyphPointCount > 16_384 || pointCount > 16_384 - glyphPointCount)
            {
                return false;
            }

            pointCount += glyphPointCount;
            int instructionLength = U16(cursor);
            cursor += 2;
            RequireWithin(cursor, instructionLength, end);
            cursor += instructionLength;
            byte[] flags = new byte[glyphPointCount];
            int count = 0;
            while (count < glyphPointCount)
            {
                RequireWithin(cursor, 1, end);
                byte flag = _data[cursor++];
                flags[count++] = flag;
                if ((flag & 8) != 0)
                {
                    RequireWithin(cursor, 1, end);
                    int repeat = _data[cursor++];
                    if (repeat > glyphPointCount - count)
                    {
                        return false;
                    }

                    Array.Fill(flags, flag, count, repeat);
                    count += repeat;
                }
            }
            short[] xs = new short[glyphPointCount];
            int x = 0;
            for (int i = 0; i < glyphPointCount; i++)
            {
                int delta;
                if ((flags[i] & 2) != 0)
                {
                    RequireWithin(cursor, 1, end);
                    delta = _data[cursor++];
                    if ((flags[i] & 16) == 0)
                    {
                        delta = -delta;
                    }
                }
                else if ((flags[i] & 16) != 0)
                {
                    delta = 0;
                }
                else
                {
                    delta = I16(cursor);
                    cursor += 2;
                    RequireWithin(cursor - 2, 2, end);
                }
                x = unchecked(x + delta);
                if (x < short.MinValue || x > short.MaxValue)
                {
                    return false;
                }

                xs[i] = (short)x;
            }
            short[] ys = new short[glyphPointCount];
            int y = 0;
            for (int i = 0; i < glyphPointCount; i++)
            {
                int delta;
                if ((flags[i] & 4) != 0)
                {
                    RequireWithin(cursor, 1, end);
                    delta = _data[cursor++];
                    if ((flags[i] & 32) == 0)
                    {
                        delta = -delta;
                    }
                }
                else if ((flags[i] & 32) != 0)
                {
                    delta = 0;
                }
                else
                {
                    RequireWithin(cursor, 2, end);
                    delta = I16(cursor);
                    cursor += 2;
                }
                y = unchecked(y + delta);
                if (y < short.MinValue || y > short.MaxValue)
                {
                    return false;
                }

                ys[i] = (short)y;
            }
            int baseIndex = output.Count;
            for (int i = 0; i < glyphPointCount; i++)
            {
                Vector2 p = transform.Apply(new Vector2(xs[i], ys[i])) + translation;
                output.Add(new GlyphPoint(p, (flags[i] & 1) != 0));
            }
            for (int i = 0; i < contourEnds.Length; i++)
            {
                ends.Add(baseIndex + contourEnds[i]);
            }

            return true;
        }

        int componentCursor = start + 10;
        bool more;
        do
        {
            if (++componentCount > 256)
            {
                return false;
            }

            RequireWithin(componentCursor, 4, end);
            ushort flags = U16(componentCursor);
            int componentGlyph = U16(componentCursor + 2);
            componentCursor += 4;
            bool words = (flags & 1) != 0, xyValues = (flags & 2) != 0;
            int arg1, arg2;
            if (words)
            {
                RequireWithin(componentCursor, 4, end);
                arg1 = xyValues ? I16(componentCursor) : U16(componentCursor);
                arg2 = xyValues ? I16(componentCursor + 2) : U16(componentCursor + 2);
                componentCursor += 4;
            }
            else
            {
                RequireWithin(componentCursor, 2, end);
                arg1 = xyValues ? unchecked((sbyte)_data[componentCursor]) : _data[componentCursor];
                arg2 = xyValues ? unchecked((sbyte)_data[componentCursor + 1]) : _data[componentCursor + 1];
                componentCursor += 2;
            }
            float xx = 1, xy = 0, yx = 0, yy = 1;
            if ((flags & 8) != 0)
            {
                float s = F2Dot14(componentCursor);
                componentCursor += 2;
                xx = yy = s;
            }
            else if ((flags & 64) != 0)
            {
                xx = F2Dot14(componentCursor);
                yy = F2Dot14(componentCursor + 2);
                componentCursor += 4;
            }
            else if ((flags & 128) != 0)
            {
                xx = F2Dot14(componentCursor);
                yx = F2Dot14(componentCursor + 2);
                xy = F2Dot14(componentCursor + 4);
                yy = F2Dot14(componentCursor + 6);
                componentCursor += 8;
            }
            Vector2 offset = xyValues ? new Vector2(arg1, arg2) : Vector2.Zero;
            Matrix2 childTransform = transform.Compose(new Matrix2(xx, xy, yx, yy));
            if (xyValues)
            {
                offset = ((flags & 0x800) != 0 ? childTransform : transform).Apply(offset);
            }

            if (componentGlyph >= _glyphCount)
            {
                return false;
            }

            List<GlyphPoint> componentPoints = [];
            List<int> componentEnds = [];
            if (!ReadGlyph(componentGlyph, componentPoints, componentEnds, depth + 1, childTransform, Vector2.Zero, ref componentCount, ref pointCount))
            {
                return false;
            }

            if (!xyValues)
            {
                if ((uint)arg1 >= (uint)output.Count || (uint)arg2 >= (uint)componentPoints.Count)
                {
                    return false;
                }

                offset = output[arg1].Position - componentPoints[arg2].Position;
            }
            int componentBase = output.Count;
            foreach (GlyphPoint point in componentPoints)
            {
                output.Add(new GlyphPoint(point.Position + translation + offset, point.OnCurve));
            }

            foreach (int componentEnd in componentEnds)
            {
                ends.Add(componentBase + componentEnd);
            }

            more = (flags & 32) != 0;
        } while (more);
        return true;
    }

    private static void EmitContour(List<GlyphPoint> points, int first, int last, float scale, DrawingPathBuilder builder)
    {
        if (last < first)
        {
            return;
        }

        GlyphPoint initial = points[first], final = points[last];
        Vector2 start;
        int index;
        if (initial.OnCurve)
        {
            start = initial.Position;
            index = first + 1;
        }
        else if (final.OnCurve)
        {
            start = final.Position;
            index = first;
        }
        else
        {
            start = (initial.Position + final.Position) * .5f;
            index = first;
        }
        Vector2 Convert(Vector2 point) => new(point.X * scale, -point.Y * scale);
        builder.MoveTo(Convert(start));
        Vector2 current = start;
        int processed = 0, total = last - first + 1;
        while (processed < total)
        {
            int pointIndex = first + ((index - first) % total);
            GlyphPoint point = points[pointIndex];
            if (point.OnCurve)
            {
                if (point.Position != current)
                {
                    builder.LineTo(Convert(point.Position));
                }

                current = point.Position;
                index++;
                processed++;
            }
            else
            {
                int nextIndex = first + ((pointIndex - first + 1) % total);
                GlyphPoint next = points[nextIndex];
                Vector2 end = next.OnCurve ? next.Position : (point.Position + next.Position) * .5f;
                builder.QuadTo(Convert(point.Position), Convert(end));
                current = end;
                index += next.OnCurve ? 2 : 1;
                processed += next.OnCurve ? 2 : 1;
            }
        }
        if (current != start)
        {
            builder.LineTo(Convert(start));
        }

        builder.Close();
    }

    private Cmap[] ReadCmaps()
    {
        Table table = GetTable("cmap");
        Require(table.Offset, 4);
        int count = U16(table.Offset + 2);
        Require(table.Offset + 4, count * 8);
        List<Cmap> cmaps = [];
        for (int i = 0; i < count; i++)
        {
            int record = table.Offset + 4 + i * 8;
            int platform = U16(record), encoding = U16(record + 2);
            uint relative = U32(record + 4);
            if (relative > int.MaxValue || relative + 2 > table.Length)
            {
                continue;
            }

            int offset = table.Offset + (int)relative;
            ushort format = U16(offset);
            if (format is not (4 or 12))
            {
                continue;
            }

            bool validSubtable;
            int subLength;
            if (format == 4)
            {
                if (relative + 8 > table.Length)
                {
                    continue;
                }

                subLength = U16(offset + 2);
                int segmentCount = U16(offset + 6) / 2;
                validSubtable = subLength >= 16 && relative + subLength <= table.Length &&
                    segmentCount > 0 && 16 + segmentCount * 8 <= subLength;
            }
            else
            {
                if (relative + 16 > table.Length)
                {
                    continue;
                }

                uint length = U32(offset + 4), groups = U32(offset + 12);
                subLength = length <= int.MaxValue ? (int)length : 0;
                validSubtable = subLength >= 16 && relative + length <= table.Length &&
                    groups <= (length - 16) / 12;
            }
            if (!validSubtable)
            {
                continue;
            }

            if (format == 4 && (platform == 0 || platform == 3 && encoding is 1 or 0) ||
                format == 12 && (platform == 0 || platform == 3 && encoding == 10))
            {
                cmaps.Add(new Cmap(format, offset, subLength, platform == 3 ? 0 : 1));
            }
        }
        cmaps.Sort((a, b) => a.Priority.CompareTo(b.Priority));
        if (cmaps.Count == 0)
        {
            throw new ArgumentException("The font has no supported Unicode character map.");
        }

        return cmaps.ToArray();
    }

    private bool TryMap12(Cmap cmap, uint codePoint, out uint glyphId)
    {
        glyphId = 0;
        uint groups = U32(cmap.Offset + 12);
        int low = 0, high = checked((int)groups - 1);
        while (low <= high)
        {
            int mid = low + ((high - low) >> 1), item = cmap.Offset + 16 + mid * 12;
            uint first = U32(item), last = U32(item + 4);
            if (codePoint < first)
            {
                high = mid - 1;
            }
            else if (codePoint > last)
            {
                low = mid + 1;
            }
            else
            {
                glyphId = U32(item + 8) + codePoint - first;
                return glyphId < _glyphCount;
            }
        }
        return false;
    }

    private bool TryMap4(Cmap cmap, ushort codePoint, out uint glyphId)
    {
        glyphId = 0;
        int segCount = U16(cmap.Offset + 6) / 2;
        int endCodes = cmap.Offset + 14, startCodes = endCodes + segCount * 2 + 2;
        int deltas = startCodes + segCount * 2, ranges = deltas + segCount * 2;
        for (int i = 0; i < segCount; i++)
        {
            ushort end = U16(endCodes + i * 2);
            if (codePoint > end)
            {
                continue;
            }

            ushort start = U16(startCodes + i * 2);
            if (codePoint < start)
            {
                return false;
            }

            short delta = I16(deltas + i * 2);
            ushort range = U16(ranges + i * 2);
            if (range == 0)
            {
                glyphId = (uint)((codePoint + delta) & 0xffff);
            }
            else
            {
                int address = ranges + i * 2 + range + (codePoint - start) * 2;
                if (address < cmap.Offset || (long)address + 2 > (long)cmap.Offset + cmap.Length)
                {
                    return false;
                }

                ushort value = U16(address);
                glyphId = value == 0 ? 0u : (uint)((value + delta) & 0xffff);
            }
            return glyphId < _glyphCount;
        }
        return false;
    }

    private string ReadFamilyName()
    {
        if (!_tables.TryGetValue(Tag("name"), out Table table))
        {
            return "Unknown";
        }

        if (table.Length < 6)
        {
            return "Unknown";
        }

        int count = U16(table.Offset + 2), strings = table.Offset + U16(table.Offset + 4);
        string? fallback = null;
        for (int i = 0; i < count; i++)
        {
            int record = table.Offset + 6 + i * 12;
            RequireWithin(record, 12, table.Offset + table.Length);
            int platform = U16(record), nameId = U16(record + 6), length = U16(record + 8), offset = strings + U16(record + 10);
            if (nameId is not (1 or 16) || offset < table.Offset || offset + length > table.Offset + table.Length)
            {
                continue;
            }

            string value;
            if (platform is 0 or 3)
            {
                value = Encoding.BigEndianUnicode.GetString(_data, offset, length);
            }
            else
            {
                value = Encoding.Latin1.GetString(_data, offset, length);
            }

            value = value.Trim('\0', ' ');
            if (value.Length == 0)
            {
                continue;
            }

            if (nameId == 16 || platform == 3)
            {
                return value;
            }

            fallback ??= value;
        }
        return fallback ?? "Unknown";
    }

    private void ReadKerning()
    {
        if (!_tables.TryGetValue(Tag("kern"), out Table table) || table.Length < 4)
        {
            return;
        }

        int count = U16(table.Offset + 2), cursor = table.Offset + 4, limit = table.Offset + table.Length;
        for (int i = 0; i < count && cursor + 6 <= limit; i++)
        {
            int length = U16(cursor + 2);
            if (length < 6 || cursor + length > limit)
            {
                return;
            }

            ushort coverage = U16(cursor + 4);
            if ((coverage >> 8) == 0 && (coverage & 1) != 0 && length >= 14)
            {
                int pairs = U16(cursor + 6), pair = cursor + 14;
                if (pair + pairs * 6 <= cursor + length)
                {
                    for (int p = 0; p < pairs; p++)
                    {
                        uint key = U32(pair + p * 6);
                        _kerning[key] = I16(pair + p * 6 + 4);
                    }
                }
            }
            cursor += length;
        }
    }

    private (short XMin, short YMin, short XMax, short YMax) GetBounds(int glyphId)
    {
        Table glyf = GetTable("glyf");
        int offset = checked(glyf.Offset + (int)_glyphOffsets[glyphId]);
        if (_glyphOffsets[glyphId + 1] - _glyphOffsets[glyphId] < 10)
        {
            return default;
        }

        return (I16(offset + 2), I16(offset + 4), I16(offset + 6), I16(offset + 8));
    }

    private Table GetTable(string name)
    {
        if (!_tables.TryGetValue(Tag(name), out Table table))
        {
            throw new ArgumentException($"The font is missing the required {name} table.");
        }

        int minimum = name switch { "head" => 54, "hhea" => 36, "maxp" => 6, "hmtx" => 4, "loca" => 2, "glyf" => 0, "cmap" => 4, _ => 0 };
        if (table.Length < minimum)
        {
            throw new ArgumentException($"The font's {name} table is truncated.");
        }

        return table;
    }

    private ushort U16(int offset)
    {
        Require(offset, 2);
        return BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset, 2));
    }
    private short I16(int offset)
    {
        Require(offset, 2);
        return BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(offset, 2));
    }
    private uint U32(int offset)
    {
        Require(offset, 4);
        return BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset, 4));
    }
    private float F2Dot14(int offset) => I16(offset) / 16384f;
    private void Require(int offset, int length)
    {
        if (offset < 0 || length < 0 || (long)offset + length > _data.Length)
        {
            throw new ArgumentException("The font data is truncated.");
        }
    }
    private void RequireWithin(int offset, int length, int limit)
    {
        Require(offset, length);
        if ((long)offset + length > limit)
        {
            throw new ArgumentException("A glyph record is truncated.");
        }
    }
    private static uint Tag(string text) => ((uint)text[0] << 24) | ((uint)text[1] << 16) | ((uint)text[2] << 8) | text[3];
    private static ReadOnlySpan<byte> ReadStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream memory = new();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private readonly record struct Table(int Offset, int Length);
    private readonly record struct HorizontalMetric(ushort Advance, short Bearing);
    private readonly record struct Cmap(ushort Format, int Offset, int Length, int Priority);
    private readonly record struct GlyphPoint(Vector2 Position, bool OnCurve);
    private readonly record struct Matrix2(float XX, float XY, float YX, float YY)
    {
        public static Matrix2 Identity => new(1, 0, 0, 1);
        public Vector2 Apply(Vector2 p) => new(XX * p.X + XY * p.Y, YX * p.X + YY * p.Y);
        public Matrix2 Compose(Matrix2 b) => new(XX * b.XX + XY * b.YX, XX * b.XY + XY * b.YY, YX * b.XX + YY * b.YX, YX * b.XY + YY * b.YY);
    }
}
