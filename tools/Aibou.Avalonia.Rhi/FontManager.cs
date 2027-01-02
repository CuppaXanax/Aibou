using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Aibou.Drawing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;

namespace Aibou.Avalonia.Rhi;

public sealed record RhiFont(Func<Stream> Open, FontWeight Weight = FontWeight.Normal, FontStyle Style = FontStyle.Normal);

internal sealed class FontManager(params RhiFont[] sources) : IFontManagerImpl
{
    private readonly Lazy<Font[]> _faces = new(() => sources.Select(source =>
    {
        using var stream = source.Open();
        return new Font(stream, FontSimulations.None, source.Weight, source.Style);
    }).ToArray());

    public string GetDefaultFontFamilyName() => _faces.Value[0].FamilyName;
    public string[] GetInstalledFontFamilyNames(bool checkForUpdates) =>
        _faces.Value.Select(static face => face.FamilyName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private IEnumerable<Font> Candidates(string? name, FontStyle style, FontWeight weight) =>
        _faces.Value.OrderByDescending(face => string.Equals(face.FamilyName, name, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(face => face.Style == style).ThenBy(face => Math.Abs((int)face.Weight - (int)weight));

    public bool TryMatchCharacter(int codepoint, FontStyle style, FontWeight weight, FontStretch stretch,
        string? familyName, CultureInfo? culture, out IPlatformTypeface typeface)
    {
        typeface = Candidates(familyName, style, weight).FirstOrDefault(
            face => face.Face.TryGetGlyphId(codepoint, out uint id) && id != 0)!;
        return typeface is not null;
    }

    public bool TryCreateGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
        out IPlatformTypeface typeface)
    {
        typeface = Candidates(familyName, style, weight).FirstOrDefault(
            face => string.Equals(face.FamilyName, familyName, StringComparison.OrdinalIgnoreCase))!;
        return typeface is not null;
    }

    public bool TryCreateGlyphTypeface(Stream stream, FontSimulations simulations, out IPlatformTypeface typeface)
    {
        typeface = new Font(stream, simulations);
        return true;
    }

    public bool TryGetFamilyTypefaces(string familyName, out IReadOnlyList<Typeface> typefaces)
    {
        typefaces = _faces.Value.Where(face => string.Equals(face.FamilyName, familyName, StringComparison.OrdinalIgnoreCase))
            .Select(face => new Typeface(face.FamilyName, face.Style, face.Weight)).ToArray();
        return typefaces.Count != 0;
    }
}

internal sealed class Font(Stream stream, FontSimulations simulations, FontWeight weight = FontWeight.Normal,
    FontStyle style = FontStyle.Normal) : IPlatformTypeface
{
    public TrueTypeFontFace Face { get; } = new(stream);
    public string FamilyName => Face.FamilyName;
    public FontWeight Weight => weight;
    public FontStyle Style => style;
    public FontStretch Stretch => FontStretch.Normal;
    public FontSimulations FontSimulations => simulations;

    public bool TryGetStream(out Stream stream)
    {
        stream = new MemoryStream(Face.CopyFontData(), writable: false);
        return true;
    }

    public bool TryGetTable(OpenTypeTag tag, out ReadOnlyMemory<byte> table)
    {
        // TrueTypeFontFace validates all table extents at construction.
        var data = Face.OpenTypeData;
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.Span[4..]);
        for (int i = 0; i < count; i++)
        {
            var entry = data.Span.Slice(12 + i * 16, 16);
            if (BinaryPrimitives.ReadUInt32BigEndian(entry) == (uint)tag)
            {
                table = data.Slice(BinaryPrimitives.ReadInt32BigEndian(entry[8..]),
                    BinaryPrimitives.ReadInt32BigEndian(entry[12..]));
                return true;
            }
        }
        table = default;
        return false;
    }

    public void Dispose() => Face.Dispose();
}

internal sealed class PositionedRun : IGlyphRunImpl
{
    public PositionedRun(GlyphTypeface typeface, double size, IReadOnlyList<GlyphInfo> glyphs, Point origin)
    {
        FontRenderingEmSize = size;
        BaselineOrigin = origin;
        var face = ((Font)typeface.PlatformTypeface).Face;
        var positions = new DrawingPositionedGlyph[glyphs.Count];
        double advance = 0;
        DrawingRect bounds = default;
        for (int i = 0; i < positions.Length; i++)
        {
            var glyph = glyphs[i];
            var metrics = face.GetGlyphMetrics(glyph.GlyphIndex, (float)size);
            var position = new Vector2((float)(advance + glyph.GlyphOffset.X), (float)-glyph.GlyphOffset.Y);
            positions[i] = new(glyph.GlyphIndex, position, metrics);
            var box = metrics.Bounds;
            bounds = bounds.Union(new(box.X + position.X, box.Y + position.Y, box.Width, box.Height));
            advance += glyph.GlyphAdvance;
        }
        Bounds = new Rect(bounds.X + origin.X, bounds.Y + origin.Y, bounds.Width, bounds.Height);
        Run = new DrawingGlyphRun(face, (float)size, positions);
    }

    public DrawingGlyphRun Run { get; }
    public double FontRenderingEmSize { get; }
    public Point BaselineOrigin { get; }
    public Rect Bounds { get; }
    public IReadOnlyList<float> GetIntersections(float upper, float lower) => [];
    public void Dispose() { }
}
