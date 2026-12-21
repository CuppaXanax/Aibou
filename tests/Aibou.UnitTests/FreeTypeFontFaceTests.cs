using System.Numerics;
using System.Buffers.Binary;
using System.Text;
using Aibou.Drawing;
using Aibou.Plugin.FreeType;
using Aibou.Plugin.HarfBuzz;
using Aibou.Plugin.FreeType.Native;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class FreeTypeFontFaceTests
{
    [Fact]
    public void BlankOutlineCachesAnEmptyRasterWithItsAdvance()
    {
        using FreeTypeFontFace face = new(DrawingTypographyTests.CreateMinimalFont());
        using DrawingGlyphCache cache = new();
        DrawingGlyphCacheVariant variant = new(DrawingFontHintingMode.Normal);
        Assert.True(cache.TryGetOrRasterize(face, 0, 24, variant, out DrawingGlyphRaster blank));
        Assert.True(blank.Pixels.IsEmpty);
        Assert.Equal(12, blank.Info.Metrics.Advance);
        Assert.True(cache.TryGetRaster(face, 0, 24, variant, out _));
    }

    [Fact]
    public void CopiesFontBytesAndProvidesMetricsOutlinesAndHintedCoverage()
    {
        byte[] source = DrawingTypographyTests.CreateMinimalFont();
        using FreeTypeFontFace face = new(source);
        Array.Clear(source);

        Assert.Equal("Test Sans", face.FamilyName);
        Assert.Equal(0, face.FaceIndex);
        Assert.Equal(1000, face.UnitsPerEm);
        Assert.False(((IDrawingColorGlyphFontFace)face).IsColorGlyph(0));
        Assert.Equal(
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage,
            face.RasterCapabilities);
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Assert.Equal(1u, glyphId);
        Assert.False(((IDrawingColorGlyphFontFace)face).IsColorGlyph(glyphId));
        Assert.False(face.TryGetGlyphId('B', out _));
        Assert.Equal(12, face.GetGlyphMetrics(glyphId, 20).Advance, 3);

        DrawingPathBuilder builder = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 20, builder));
        Assert.NotEmpty(builder.Build().Verbs.ToArray());

        DrawingGlyphCacheVariant variant = new(DrawingFontHintingMode.Normal);
        Assert.True(face.TryRasterizeGlyph(glyphId, 20, variant, out DrawingGlyphRaster raster));
        Assert.Equal(DrawingPixelFormat.A8Unorm, raster.Info.PixelFormat);
        Assert.True(raster.Info.Width > 0);
        Assert.True(raster.Info.Height > 0);
        Assert.Contains((byte)255, raster.Pixels.ToArray());

        using DrawingGlyphCache cache = new();
        Assert.True(cache.TryGetOrRasterize(face, glyphId, 20, variant, out _));
        Assert.True(cache.TryGetOrRasterize(face, glyphId, 20, variant, out _));
        AllocationGate.AssertZeroAllocation(
            () => Assert.True(cache.TryGetOrRasterize(face, glyphId, 20, variant, out _)),
            warmupFrames: 5,
            measuredFrames: 20);
        Assert.Equal(26, cache.CacheHits);
        AllocationGate.AssertZeroAllocation(
            () => Assert.False(((IDrawingColorGlyphFontFace)face).IsColorGlyph(glyphId)),
            warmupFrames: 5,
            measuredFrames: 20);
        byte[] stablePixels = raster.Pixels.ToArray();
        face.Dispose();
        Assert.Equal(stablePixels, raster.Pixels.ToArray());
    }

    [Fact]
    public void ConvertsCoverageToRequestedColorChannelsAndFractionalPlacement()
    {
        string? path = FindWindowsFont("arial.ttf");
        if (path is null)
        {
            return;
        }

        using FreeTypeFontFace face = new(File.ReadAllBytes(path));
        Assert.True(face.TryGetGlyphId('S', out uint glyphId));

        DrawingGlyphCacheVariant rgbaVariant = new(
            DrawingFontHintingMode.Light,
            DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Straight,
            new Vector2(0.5f, 0.25f));
        Assert.True(face.TryRasterizeGlyph(glyphId, 20, rgbaVariant, out DrawingGlyphRaster raster));
        Assert.Equal(4, raster.Info.RowStrideBytes / raster.Info.Width);
        for (int i = 0; i < raster.Pixels.Length; i += 4)
        {
            byte expectedColor = raster.Pixels.Span[i + 3] == 0 ? (byte)0 : byte.MaxValue;
            Assert.Equal(expectedColor, raster.Pixels.Span[i]);
            Assert.Equal(expectedColor, raster.Pixels.Span[i + 1]);
            Assert.Equal(expectedColor, raster.Pixels.Span[i + 2]);
        }

        DrawingGlyphCacheVariant coverageVariant = new(
            DrawingFontHintingMode.Light,
            DrawingPixelFormat.A8Unorm,
            DrawingAlphaMode.Straight,
            rgbaVariant.FractionalOffset);
        Assert.True(face.TryRasterizeGlyph(glyphId, 20, coverageVariant, out DrawingGlyphRaster coverage));
        Assert.Equal(raster.Info.Width, coverage.Info.Width);
        Assert.Equal(raster.Info.Height, coverage.Info.Height);
        for (int i = 0; i < coverage.Pixels.Length; i++)
        {
            Assert.Equal(coverage.Pixels.Span[i], raster.Pixels.Span[i * 4 + 3]);
        }

        DrawingGlyphCacheVariant defaultVariant = new(DrawingFontHintingMode.Light);
        Assert.True(face.TryRasterizeGlyph(glyphId, 20, defaultVariant, out DrawingGlyphRaster defaultRaster));
        Assert.NotEqual(defaultRaster.Pixels.ToArray(), raster.Pixels.ToArray());
    }

    [Fact]
    public void RejectsInvalidDataAndDisposalIsIdempotent()
    {
        Assert.Throws<FreeTypeNativeException>(() => new FreeTypeFontFace([1, 2, 3]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FreeTypeFontFace(DrawingTypographyTests.CreateMinimalFont(), faceIndex: -1));

        FreeTypeFontFace face = new(DrawingTypographyTests.CreateMinimalFont());
        face.Dispose();
        face.Dispose();
        Assert.Throws<ObjectDisposedException>(() => face.TryGetGlyphId('A', out _));
        Assert.Throws<ObjectDisposedException>(() => _ = face.OpenTypeData);
    }

    [Fact]
    public void SerializesConcurrentNativeMetricsOutlinesAndRasterization()
    {
        using FreeTypeFontFace face = new(DrawingTypographyTests.CreateMinimalFont());
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Parallel.For(0, 64, _ =>
        {
            Assert.True(face.GetGlyphMetrics(glyphId, 20).Advance > 0);
            DrawingPathBuilder builder = new();
            Assert.True(face.TryGetGlyphOutline(glyphId, 20, builder));
            Assert.True(face.TryRasterizeGlyph(
                glyphId,
                20,
                DrawingGlyphCacheVariant.Default,
                out DrawingGlyphRaster raster));
            Assert.True(raster.Info.Width > 0);
        });
    }

    [Fact]
    public void ReadsCffOutlinesAndRasterizesThemThroughFreeType()
    {
        using FreeTypeFontFace face = new(CreateCffFont());
        Assert.Equal("CFF Fixture", face.FamilyName);
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Assert.Equal(12, face.GetGlyphMetrics(glyphId, 20).Advance, 3);

        DrawingPathBuilder outline = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 20, outline));
        Assert.Contains(DrawingPathVerb.LineTo, outline.Build().Verbs.ToArray());
        Assert.True(face.TryRasterizeGlyph(
            glyphId,
            20,
            DrawingGlyphCacheVariant.Default,
            out DrawingGlyphRaster raster));
        Assert.True(raster.Info.Width > 0);
    }

    [Fact]
    public void ScalesBitmapOnlyStrikePixelsAndMetricsToRequestedPpem()
    {
        using FreeTypeFontFace face = new(CreateBitmapOnlyBdf());
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));

        DrawingGlyphMetrics sourceMetrics = face.GetGlyphMetrics(glyphId, 109);
        DrawingGlyphMetrics scaledMetrics = face.GetGlyphMetrics(glyphId, 16);
        Assert.Equal(109, sourceMetrics.Advance, 2);
        Assert.Equal(16, scaledMetrics.Advance, 1);
        Assert.True(face.TryRasterizeGlyph(
            glyphId,
            16,
            DrawingGlyphCacheVariant.Default,
            out DrawingGlyphRaster raster));
        Assert.Equal(16, raster.Info.Width);
        Assert.Equal(16, raster.Info.Height);
        Assert.Equal(16, raster.Info.Metrics.Advance, 1);
        Assert.NotEqual(109, raster.Info.Width);
        Assert.Contains((byte)255, raster.Pixels.ToArray());
    }

    [Fact]
    public void DiscoversVariableAxesAndRestoresDefaultsBetweenOperations()
    {
        string? path = FindWindowsFont("SegUIVar.ttf");
        if (path is null)
        {
            return;
        }

        using FreeTypeFontFace face = new(File.ReadAllBytes(path));
        FreeTypeFontVariationAxis[] axes = face.VariationAxes.ToArray();
        Assert.NotEmpty(axes);
        FreeTypeFontVariationAxis weight = Assert.Single(axes, static axis => axis.Tag == Tag("wght"));
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        DrawingPathBuilder regular = new();
        DrawingPathBuilder bold = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 32, DrawingFontVariations.Empty, regular));
        Assert.True(face.TryGetGlyphOutline(
            glyphId,
            32,
            new DrawingFontVariations([new DrawingFontVariation(weight.Tag, weight.Maximum)]),
            bold));
        Assert.False(regular.Build().Points.Span.SequenceEqual(bold.Build().Points.Span));

        DrawingFontVariations boldVariations = new([new DrawingFontVariation(weight.Tag, weight.Maximum)]);
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingGlyphRun shaped = shaper.Shape(
            "A".AsSpan(),
            new DrawingTextStyle(face, 32, DrawingColor.White) { Variations = boldVariations });
        Assert.Equal(boldVariations, shaped.Variations);

        face.ResetVariations();
        DrawingPathBuilder regularAgain = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 32, regularAgain));
        Assert.True(regular.Build().Points.Span.SequenceEqual(regularAgain.Build().Points.Span));
    }

    [Fact]
    public void AppliesVariableWidthCoordinatesToNativeGlyphMetrics()
    {
        string? path = FindWindowsFont("bahnschrift.ttf");
        if (path is null)
        {
            return;
        }

        using FreeTypeFontFace face = new(File.ReadAllBytes(path));
        FreeTypeFontVariationAxis? width = face.VariationAxes
            .ToArray()
            .Where(static axis => axis.Tag == Tag("wdth"))
            .Select(static axis => (FreeTypeFontVariationAxis?)axis)
            .FirstOrDefault();
        if (width is not FreeTypeFontVariationAxis axis)
        {
            return;
        }

        Assert.True(face.TryGetGlyphId('M', out uint glyphId));
        float defaultAdvance = face.GetGlyphMetrics(glyphId, 32, DrawingFontVariations.Empty).Advance;
        float wideAdvance = face.GetGlyphMetrics(
            glyphId,
            32,
            new DrawingFontVariations([new DrawingFontVariation(axis.Tag, axis.Minimum)])).Advance;
        Assert.True(
            defaultAdvance != wideAdvance,
            $"Expected the wdth axis ({axis.Minimum}, {axis.Default}, {axis.Maximum}) to alter M advance ({defaultAdvance}, {wideAdvance}).");
    }

    [Fact]
    public void OpensCollectionFacesAndRasterizesColorEmojiWhenSystemFontsAreAvailable()
    {
        string? collectionPath = FindWindowsFont("cambria.ttc");
        if (collectionPath is not null)
        {
            byte[] collection = File.ReadAllBytes(collectionPath);
            using FreeTypeFontFace first = new(collection, faceIndex: 0);
            using FreeTypeFontFace second = new(collection, faceIndex: 1);
            Assert.Equal(0, first.FaceIndex);
            Assert.Equal(1, second.FaceIndex);
            Assert.NotEmpty(first.FamilyName);
            Assert.NotEmpty(second.FamilyName);
        }

        string? emojiPath = FindWindowsFont("seguiemj.ttf");
        if (emojiPath is null)
        {
            return;
        }

        using FreeTypeFontFace emoji = new(File.ReadAllBytes(emojiPath));
        IDrawingColorGlyphFontFace colorFace = emoji;
        Assert.True((emoji.RasterCapabilities & DrawingFontRasterCapabilities.PremultipliedColor) != 0);
        Assert.True(
            emoji.TryGetGlyphId(0x1f600, out uint glyphId),
            "The installed emoji font must map the grinning-face fixture glyph.");
        using FreeTypeNativeLibrary nativeLibrary = new();
        using FreeTypeNativeFace nativeFace = nativeLibrary.OpenMemoryFace(File.ReadAllBytes(emojiPath));
        FreeTypeNativeAbi.FaceInfo nativeInfo = nativeFace.GetInfo();
        FreeTypeNativeAbi.PaletteData palette = nativeFace.GetPaletteData();
        FreeTypeNativeAbi.ColorLayerIterator iterator = default;
        int colorLayerCount = 0;
        while (nativeFace.TryGetColorGlyphLayer(
            glyphId,
            ref iterator,
            out uint layerGlyph,
            out uint colorIndex))
        {
            Assert.True(layerGlyph < nativeInfo.GlyphCount);
            Assert.True(colorIndex == 0xffff || colorIndex < palette.PaletteEntryCount);
            colorLayerCount++;
        }

        Assert.True(colorLayerCount > 0, "The fixture emoji glyph must have COLR v0 layers.");
        Assert.True(colorFace.IsColorGlyph(glyphId));
        if (emoji.TryGetGlyphId('A', out uint nonColorGlyph))
        {
            Assert.False(colorFace.IsColorGlyph(nonColorGlyph));
        }

        AllocationGate.AssertZeroAllocation(
            () => Assert.True(colorFace.IsColorGlyph(glyphId)),
            warmupFrames: 5,
            measuredFrames: 20);

        DrawingGlyphCacheVariant color = new(
            DrawingFontHintingMode.Normal,
            DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Premultiplied);
        Assert.True(emoji.TryRasterizeGlyph(glyphId, 32, color, out DrawingGlyphRaster raster));
        Assert.Equal(4, raster.Info.RowStrideBytes / raster.Info.Width);
        byte[] pixels = raster.Pixels.ToArray();
        Assert.Contains((byte)255, pixels.Where((_, index) => index % 4 == 3));
        Assert.Contains(
            pixels.Where((_, index) => index % 4 != 3),
            static value => value != 0);
        Assert.Contains(
            Enumerable.Range(0, pixels.Length / 4),
            index => pixels[index * 4] != pixels[index * 4 + 1] ||
                pixels[index * 4 + 1] != pixels[index * 4 + 2]);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = pixels[i + 3];
            Assert.True(pixels[i] <= alpha && pixels[i + 1] <= alpha && pixels[i + 2] <= alpha);
        }

        DrawingGlyphCacheVariant bgra = new(
            DrawingFontHintingMode.Normal,
            DrawingPixelFormat.Bgra8Unorm,
            DrawingAlphaMode.Premultiplied);
        Assert.True(emoji.TryRasterizeGlyph(glyphId, 32, bgra, out DrawingGlyphRaster bgraRaster));
        Assert.Equal(pixels.Length, bgraRaster.Pixels.Length);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(pixels[i], bgraRaster.Pixels.Span[i + 2]);
            Assert.Equal(pixels[i + 1], bgraRaster.Pixels.Span[i + 1]);
            Assert.Equal(pixels[i + 2], bgraRaster.Pixels.Span[i]);
            Assert.Equal(pixels[i + 3], bgraRaster.Pixels.Span[i + 3]);
        }
    }

    private static string? FindWindowsFont(string name)
    {
        string fontsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        string path = Path.Combine(fontsDirectory, name);
        return File.Exists(path) ? path : null;
    }

    private static byte[] CreateBitmapOnlyBdf()
    {
        StringBuilder bdf = new();
        bdf.AppendLine("STARTFONT 2.1");
        bdf.AppendLine("FONT -misc-fixed-medium-r-normal--109-100-100-100-c-60-iso10646-1");
        bdf.AppendLine("SIZE 109 72 72");
        bdf.AppendLine("FONTBOUNDINGBOX 109 109 0 0");
        bdf.AppendLine("STARTPROPERTIES 2");
        bdf.AppendLine("FONT_ASCENT 109");
        bdf.AppendLine("FONT_DESCENT 0");
        bdf.AppendLine("ENDPROPERTIES");
        bdf.AppendLine("CHARS 1");
        bdf.AppendLine("STARTCHAR A");
        bdf.AppendLine("ENCODING 65");
        bdf.AppendLine("SWIDTH 1000 0");
        bdf.AppendLine("DWIDTH 109 0");
        bdf.AppendLine("BBX 109 109 0 0");
        bdf.AppendLine("BITMAP");
        string row = new('F', 28);
        for (int i = 0; i < 109; i++)
        {
            bdf.AppendLine(row);
        }

        bdf.AppendLine("ENDCHAR");
        bdf.AppendLine("ENDFONT");
        return Encoding.ASCII.GetBytes(bdf.ToString());
    }

    private static uint Tag(string value) =>
        ((uint)value[0] << 24) | ((uint)value[1] << 16) | ((uint)value[2] << 8) | value[3];

    private static byte[] CreateCffFont()
    {
        byte[] nameIndex = CreateCffIndex(Encoding.ASCII.GetBytes("CFF Fixture"));
        byte[] stringIndex = CreateCffIndex();
        byte[] globalSubrIndex = CreateCffIndex();
        byte[] charset = [0, 0, 34];
        byte[] charStrings = CreateCffIndex(
            [14],
            [
                139, 139, 21,
                248, 136, 139, 5,
                139, 249, 80, 5,
                252, 136, 139, 5,
                139, 253, 80, 5,
                14
            ]);
        const int TopDictDataLength = 4;
        int topDictLength = 5 + TopDictDataLength;
        int charsetOffset = 4 + nameIndex.Length + topDictLength + stringIndex.Length + globalSubrIndex.Length;
        int charStringsOffset = charsetOffset + charset.Length;
        byte[] topDict =
        [
            checked((byte)(charsetOffset + 139)), 15,
            checked((byte)(charStringsOffset + 139)), 17
        ];
        byte[] topDictIndex = CreateCffIndex(topDict);
        byte[] cff = [.. new byte[] { 1, 0, 4, 1 }, .. nameIndex, .. topDictIndex,
            .. stringIndex, .. globalSubrIndex, .. charset, .. charStrings];

        Dictionary<string, byte[]> tables = new(StringComparer.Ordinal)
        {
            ["CFF "] = cff,
            ["cmap"] = CreateCffCmap(),
            ["head"] = CreateCffHead(),
            ["hhea"] = CreateCffHhea(),
            ["hmtx"] = CreateCffHmtx(),
            ["maxp"] = [0, 0, 0x50, 0, 0, 2],
            ["name"] = CreateCffName(),
            ["post"] = new byte[32]
        };
        BinaryPrimitives.WriteUInt32BigEndian(tables["post"], 0x00030000);

        string[] tableNames = tables.Keys.Order(StringComparer.Ordinal).ToArray();
        int tableStart = 12 + tableNames.Length * 16;
        int fontLength = tableStart;
        foreach (string tableName in tableNames)
        {
            fontLength = Align4(fontLength + tables[tableName].Length);
        }

        byte[] font = new byte[fontLength];
        BinaryPrimitives.WriteUInt32BigEndian(font, 0x4f54544f);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), checked((ushort)tableNames.Length));
        int offset = tableStart;
        for (int i = 0; i < tableNames.Length; i++)
        {
            string tableName = tableNames[i];
            byte[] data = tables[tableName];
            int record = 12 + i * 16;
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record), Tag(tableName));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 8), checked((uint)offset));
            BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(record + 12), checked((uint)data.Length));
            data.CopyTo(font, offset);
            offset = Align4(offset + data.Length);
        }

        return font;
    }

    private static byte[] CreateCffIndex(params byte[][] objects)
    {
        using MemoryStream result = new();
        Span<byte> value = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(value, checked((ushort)objects.Length));
        result.Write(value);
        if (objects.Length == 0)
        {
            return result.ToArray();
        }

        result.WriteByte(1);
        int offset = 1;
        result.WriteByte(checked((byte)offset));
        foreach (byte[] item in objects)
        {
            offset = checked(offset + item.Length);
            result.WriteByte(checked((byte)offset));
        }
        foreach (byte[] item in objects)
        {
            result.Write(item);
        }

        return result.ToArray();
    }

    private static byte[] CreateCffCmap()
    {
        byte[] data = new byte[12 + 262];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 262);
        data[12 + 6 + 'A'] = 1;
        return data;
    }

    private static byte[] CreateCffHead()
    {
        byte[] data = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), 0x5f0f3cf5);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 1000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 0);
        return data;
    }

    private static byte[] CreateCffHhea()
    {
        byte[] data = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(4), 800);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(6), -200);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(8), 200);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 2);
        return data;
    }

    private static byte[] CreateCffHmtx()
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(data, 500);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 600);
        return data;
    }

    private static byte[] CreateCffName()
    {
        byte[] family = Encoding.BigEndianUnicode.GetBytes("CFF Fixture");
        byte[] data = new byte[18 + family.Length];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 18);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), checked((ushort)family.Length));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 0);
        family.CopyTo(data, 18);
        return data;
    }

    private static int Align4(int value) => (value + 3) & ~3;
}
