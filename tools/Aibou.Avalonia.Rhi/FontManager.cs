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

// A single, application-supplied TrueType family keeps font selection identical across hosts.
internal sealed class FontManager(Func<Stream> open) : IFontManagerImpl
{
    private readonly Lazy<Font> _default = new(() =>
    {
        using var stream = open();
        return new Font(stream, FontSimulations.None);
    });

    public string GetDefaultFontFamilyName() => _default.Value.FamilyName;
    public string[] GetInstalledFontFamilyNames(bool checkForUpdates) => [GetDefaultFontFamilyName()];

    public bool TryMatchCharacter(int codepoint, FontStyle style, FontWeight weight, FontStretch stretch,
        string? familyName, CultureInfo? culture, out IPlatformTypeface typeface)
    {
        typeface = _default.Value;
        return _default.Value.Face.TryGetGlyphId(codepoint, out _);
    }

    public bool TryCreateGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
        out IPlatformTypeface typeface)
    {
        typeface = _default.Value;
        return true;
    }

    public bool TryCreateGlyphTypeface(Stream stream, FontSimulations simulations, out IPlatformTypeface typeface)
    {
        typeface = new Font(stream, simulations);
        return true;
    }

    public bool TryGetFamilyTypefaces(string familyName, out IReadOnlyList<Typeface> typefaces)
    {
        typefaces = [new Typeface(GetDefaultFontFamilyName())];
        return true;
    }
}

internal sealed class Font(Stream stream, FontSimulations simulations) : IPlatformTypeface
{
    public TrueTypeFontFace Face { get; } = new(stream);
    public string FamilyName => Face.FamilyName;
    public FontWeight Weight => FontWeight.Normal;
    public FontStyle Style => FontStyle.Normal;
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
