using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using Aibou.Drawing;
using Aibou.Drawing.Fonts;
using Aibou.Drawing.Software;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Plugin.FreeType;
using Aibou.Plugin.HarfBuzz;
using Aibou.Surfaces;
using Aibou.UI;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class DrawingTypographyTests
{
    [Fact]
    public void BuiltinFaceShapesAndRendersPrintableText()
    {
        VectorBuiltinFontFace face = new();
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Assert.True(face.GetGlyphMetrics(glyphId, 20).Advance > 0);
        DrawingPathBuilder builder = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 20, builder));
        Assert.NotEmpty(builder.Build().Verbs.ToArray());
        Assert.All(Enumerable.Range(32, 95), codePoint => Assert.True(face.TryGetGlyphId(codePoint, out _)));
        Assert.True(face.TryGetGlyphOutline('O', 20, builder));
        Assert.Contains(DrawingPathVerb.CubicTo, builder.Build().Verbs.ToArray());

        BasicDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(face, 16, DrawingColor.White);
        DrawingGlyphRun run = shaper.Shape("Hello Aibou 123!".AsSpan(), style);
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(220, 48);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            canvas.DrawGlyphRun(run, new Vector2(4, 28), DrawingBrush.Solid(DrawingColor.White));
            canvas.DrawGlyphRun(run, new Vector2(4, 28), DrawingBrush.Solid(DrawingColor.White));
        }

        Assert.Contains(target.Image.Buffer.Span.ToArray(), static value => value != 0);
        Assert.True(device.GlyphCache.CacheMisses > 0);
        Assert.True(device.GlyphCache.CacheHits > 0);
    }

    [Fact]
    public void TrueTypeFaceLoadsSyntheticFontAndExtractsAndRendersGlyphs()
    {
        using TrueTypeFontFace face = new(CreateMinimalFont());
        Assert.Equal("Test Sans", face.FamilyName);
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Assert.Equal(1u, glyphId);
        Assert.True(face.TryGetGlyphId(0x1f600, out uint supplementaryGlyphId));
        Assert.Equal(1u, supplementaryGlyphId);
        Assert.False(face.TryGetGlyphId('B', out _));
        DrawingGlyphMetrics metrics = face.GetGlyphMetrics(glyphId, 20);
        Assert.Equal(12, metrics.Advance, 3);
        Assert.Equal(10, metrics.Bounds.Width, 3);
        Assert.Equal(-1, face.GetKerning(glyphId, glyphId, 20), 3);
        DrawingPathBuilder builder = new();
        Assert.True(face.TryGetGlyphOutline(glyphId, 20, builder));
        Assert.Contains(DrawingPathVerb.LineTo, builder.Build().Verbs.ToArray());
        Assert.True(face.TryGetGlyphOutline(2, 20, builder));
        Assert.Equal(2, builder.Build().Bounds.X, 3);

        BasicDrawingTextShaper shaper = new();
        DrawingGlyphRun run = shaper.Shape("A".AsSpan(), new DrawingTextStyle(face, 20, DrawingColor.White));
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(32, 32);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            canvas.DrawGlyphRun(run, new Vector2(8, 24), DrawingBrush.Solid(DrawingColor.White));
        }
        Assert.Contains(target.Image.Buffer.Span.ToArray(), static value => value != 0);
    }

    [Fact]
    public void TrueTypeFaceLoadsAnInstalledSystemFontWhenAvailable()
    {
        DrawingSystemFont? systemFont = FindLatinFont();
        if (systemFont is null)
        {
            return;
        }

        using TrueTypeFontFace face = systemFont.OpenFace();
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        Assert.True(glyphId > 0);
        Assert.True(face.TryGetGlyphOutline(glyphId, 18, new DrawingPathBuilder()));
    }

    [Fact]
    public void ShaperMeasuresAlignmentWrappingAndFallbackResolution()
    {
        using TrueTypeFontFace primary = new(CreateMinimalFont());
        VectorBuiltinFontFace fallback = new();
        DrawingFontFallbackChain chain = new(primary, fallback);
        Assert.True(chain.TryGetGlyphId('A', out uint primaryId));
        Assert.Equal(1u, primaryId >> 24);
        Assert.True(chain.TryGetGlyphId('B', out uint fallbackId));
        Assert.Equal(2u, fallbackId >> 24);
        Assert.Equal(fallback.GetGlyphMetrics('B', 10).Advance, chain.GetGlyphMetrics(fallbackId, 10).Advance);
        DrawingPathBuilder fallbackOutline = new();
        Assert.True(chain.TryGetGlyphOutline(fallbackId, 10, fallbackOutline));
        Assert.NotEmpty(fallbackOutline.Build().Verbs.ToArray());

        BasicDrawingTextShaper shaper = new();
        DrawingTextStyle leftStyle = new(chain, 10, DrawingColor.White) { Alignment = DrawingTextAlignment.Left, MaxWidth = 30 };
        DrawingTextStyle centerStyle = new(chain, 10, DrawingColor.White) { Alignment = DrawingTextAlignment.Center, MaxWidth = 30 };
        DrawingTextStyle rightStyle = new(chain, 10, DrawingColor.White) { Alignment = DrawingTextAlignment.Right, MaxWidth = 30 };
        DrawingGlyphRun left = shaper.Shape("AA".AsSpan(), leftStyle);
        DrawingGlyphRun center = shaper.Shape("AA".AsSpan(), centerStyle);
        DrawingGlyphRun right = shaper.Shape("AA".AsSpan(), rightStyle);
        Assert.Equal(0, left.Glyphs.Span[0].Position.X);
        Assert.True(center.Glyphs.Span[0].Position.X > left.Glyphs.Span[0].Position.X);
        Assert.True(right.Glyphs.Span[0].Position.X > center.Glyphs.Span[0].Position.X);
        Assert.Equal(5.5f, left.Glyphs.Span[1].Position.X, 3);
        DrawingGlyphRun spacedHorizontal = shaper.Shape("AA".AsSpan(),
            new DrawingTextStyle(chain, 10, DrawingColor.White) { LetterSpacing = 2 });
        Assert.Equal(7.5f, spacedHorizontal.Glyphs.Span[1].Position.X, 3);
        DrawingTextStyle spaced = new(chain, 10, DrawingColor.White)
        {
            LetterSpacing = 2,
            LineHeight = 24,
            MaxWidth = 100
        };
        DrawingGlyphRun spacedRun = shaper.Shape("A\nA".AsSpan(), spaced);
        Assert.Equal(24, spacedRun.Glyphs.Span[1].Position.Y, 3);

        DrawingTextMetrics measured = shaper.Measure("A A A".AsSpan(), leftStyle, maxWidth: 12);
        Assert.True(measured.LineCount > 1);
        Assert.True(measured.Width > 0);
        Assert.True(measured.Height > 0);
        Assert.True(measured.Baseline > 0);
        Assert.Equal(2, shaper.Shape("A😀".AsSpan(), leftStyle).Glyphs.Length);
    }

    [Fact]
    public void HarfBuzzShaperReturnsOpenTypeGlyphPositionsAndUtf16LineGeometry()
    {
        using TrueTypeFontFace face = new(CreateMinimalFont());
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(face, 20, DrawingColor.White);

        DrawingGlyphRun run = shaper.Shape("AA".AsSpan(), style);
        Assert.Equal(2, run.Glyphs.Length);
        Assert.Equal(0, run.Glyphs.Span[0].Position.X, 3);
        Assert.Equal(11, run.Glyphs.Span[1].Position.X, 3);
        Assert.Equal(2, run.Clusters.Length);
        Assert.Equal((0, 1, 0), (run.Clusters.Span[0].CharacterIndex,
            run.Clusters.Span[0].CharacterLength, run.Clusters.Span[0].LineIndex));
        Assert.Equal((1, 1, 0), (run.Clusters.Span[1].CharacterIndex,
            run.Clusters.Span[1].CharacterLength, run.Clusters.Span[1].LineIndex));
        Assert.Equal(0, run.Clusters.Span[0].LeadingX, 3);
        Assert.Equal(run.Clusters.Span[0].TrailingX, run.Clusters.Span[1].LeadingX, 3);
        Assert.True(run.Clusters.Span[1].TrailingX > run.Clusters.Span[1].LeadingX);

        DrawingTextMetrics wrapped = shaper.Measure("A A A".AsSpan(), style, maxWidth: 13);
        Assert.Equal(3, wrapped.LineCount);
        Assert.InRange(wrapped.Width, 12, 23);
        Assert.Equal(3, shaper.Shape("A A A".AsSpan(), style with { MaxWidth = 13 }).Lines.Length);
    }

    [Fact]
    public void HarfBuzzShaperPreservesRtlAndCjkClustersAndRejectsUnsupportedFaces()
    {
        using TrueTypeFontFace face = new(CreateMinimalFont());
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(face, 20, DrawingColor.White);

        DrawingGlyphRun hebrew = shaper.Shape("אב".AsSpan(), style);
        Assert.Equal(2, hebrew.Clusters.Length);
        Assert.Equal(1, hebrew.Clusters.Span[0].CharacterIndex);
        Assert.Equal(0, hebrew.Clusters.Span[1].CharacterIndex);
        Assert.True(hebrew.Clusters.Span[0].LeadingX > hebrew.Clusters.Span[0].TrailingX,
            $"RTL caret order was {hebrew.Clusters.Span[0].LeadingX} -> {hebrew.Clusters.Span[0].TrailingX}.");

        DrawingGlyphRun arabic = shaper.Shape("با".AsSpan(), style);
        Assert.Equal(2, arabic.Glyphs.Length);
        Assert.Equal(1, arabic.Clusters.Span[0].CharacterIndex);
        Assert.Equal(0, arabic.Clusters.Span[1].CharacterIndex);

        DrawingTextMetrics cjk = shaper.Measure("中文文".AsSpan(), style, maxWidth: 13);
        Assert.Equal(3, cjk.LineCount);
        string mixedText = "A אב با 中文";
        DrawingGlyphRun mixed = shaper.Shape(mixedText.AsSpan(), style);
        Assert.Equal(StringInfo.ParseCombiningCharacters(mixedText).Length, mixed.Clusters.Length);
        Assert.All(mixed.Clusters.ToArray(), cluster =>
            Assert.InRange(cluster.CharacterIndex + cluster.CharacterLength, 1, mixedText.Length));
        Assert.Throws<NotSupportedException>(() =>
            shaper.Shape("A".AsSpan(), new DrawingTextStyle(new VectorBuiltinFontFace(), 20, DrawingColor.White)));
    }

    [Fact]
    public void HarfBuzzAcceptsVendorNeutralOpenTypeSourcesAndCollectionFaceIndices()
    {
        byte[] fontCollection = CreateFontCollection(CreateMinimalFont());
        using OpenTypeTestFace face = new(fontCollection, faceIndex: 1);
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingGlyphRun run = shaper.Shape("AA".AsSpan(),
            new DrawingTextStyle(face, 20, DrawingColor.White));

        Assert.Equal(2, run.Glyphs.Length);
        Assert.Equal(11, run.Glyphs.Span[1].Position.X, 3);
    }

    [Fact]
    public void HarfBuzzRejectsMalformedOpenTypeSourcesAndInvalidCollectionIndices()
    {
        using HarfBuzzDrawingTextShaper shaper = new();
        using OpenTypeTestFace malformed = new([1, 2, 3], faceIndex: 0);
        Assert.Throws<InvalidDataException>(() => shaper.Shape("A".AsSpan(),
            new DrawingTextStyle(malformed, 20, DrawingColor.White)));

        using OpenTypeTestFace invalidStandaloneIndex = new(CreateMinimalFont(), faceIndex: 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => shaper.Shape("A".AsSpan(),
            new DrawingTextStyle(invalidStandaloneIndex, 20, DrawingColor.White)));
        using OpenTypeTestFace invalidCollectionIndex = new(CreateFontCollection(CreateMinimalFont()), faceIndex: 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => shaper.Shape("A".AsSpan(),
            new DrawingTextStyle(invalidCollectionIndex, 20, DrawingColor.White)));
    }

    [Fact]
    public void VariationCoordinatesAreImmutableAndPartOfHarfBuzzRunIdentity()
    {
        using OpenTypeTestFace face = new(CreateMinimalFont(), faceIndex: 0);
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingFontVariation[] coordinates = [new(Tag("wght"), 450)];
        DrawingFontVariations regular = new(coordinates);
        coordinates[0] = new DrawingFontVariation(Tag("wght"), 900);
        DrawingFontVariations sameCoordinates = new([new DrawingFontVariation(Tag("wght"), 450)]);
        DrawingTextStyle style = new(face, 20, DrawingColor.White) { Variations = regular };
        DrawingGlyphRun first = shaper.Shape("AA".AsSpan(), style);
        Assert.Same(regular, first.Variations);

        Assert.Same(first, shaper.Shape("AA".AsSpan(),
            style with { Variations = sameCoordinates }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), style with
        {
            Variations = new DrawingFontVariations([new DrawingFontVariation(Tag("wght"), 900)])
        }));
        Assert.Equal(450, regular.Coordinates[0].Value);
        DrawingGlyphRun portable = new BasicDrawingTextShaper().Shape("A".AsSpan(), style);
        Assert.Same(regular, portable.Variations);
        Assert.Throws<ArgumentException>(() =>
            new DrawingFontVariations([new DrawingFontVariation(Tag("wght"), 100),
                new DrawingFontVariation(Tag("wght"), 200)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawingFontVariation(Tag("wght"), float.NaN));
    }

    [Fact]
    public void HarfBuzzUsesUnicodeParagraphAndLineBreakRules()
    {
        using TrueTypeFontFace face = new(CreateMinimalFont());
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(face, 20, DrawingColor.White);

        DrawingGlyphRun crlf = shaper.Shape("A\r\nA".AsSpan(), style);
        Assert.Equal(2, crlf.Lines.Length);
        Assert.Equal((0, 1), (crlf.Lines.Span[0].CharacterIndex, crlf.Lines.Span[0].CharacterLength));
        Assert.Equal((3, 1), (crlf.Lines.Span[1].CharacterIndex, crlf.Lines.Span[1].CharacterLength));

        DrawingGlyphRun numbers = shaper.Shape("אב 12".AsSpan(), style);
        DrawingTextCluster one = Assert.Single(numbers.Clusters.ToArray(), cluster => cluster.CharacterIndex == 3);
        DrawingTextCluster two = Assert.Single(numbers.Clusters.ToArray(), cluster => cluster.CharacterIndex == 4);
        Assert.True(one.LeadingX < two.LeadingX);

        DrawingGlyphRun bracketed = shaper.Shape("A(אב)".AsSpan(), style);
        DrawingTextCluster open = Assert.Single(bracketed.Clusters.ToArray(), cluster => cluster.CharacterIndex == 1);
        DrawingTextCluster close = Assert.Single(bracketed.Clusters.ToArray(), cluster => cluster.CharacterIndex == 4);
        Assert.True(MathF.Min(open.LeadingX, open.TrailingX) < MathF.Min(close.LeadingX, close.TrailingX),
            $"Bracket cluster x ranges were open [{open.LeadingX}, {open.TrailingX}], close [{close.LeadingX}, {close.TrailingX}].");

        DrawingGlyphRun trailingWhitespace = shaper.Shape("א ".AsSpan(),
            style with { Direction = DrawingTextDirection.LeftToRight });
        DrawingTextCluster hebrew = Assert.Single(trailingWhitespace.Clusters.ToArray(),
            cluster => cluster.CharacterIndex == 0);
        DrawingTextCluster trailingSpace = Assert.Single(trailingWhitespace.Clusters.ToArray(),
            cluster => cluster.CharacterIndex == 1);
        Assert.True(MathF.Min(trailingSpace.LeadingX, trailingSpace.TrailingX) >=
            MathF.Min(hebrew.LeadingX, hebrew.TrailingX));

        string nestedIsolatesText = "A\u2067אב 12\u2069A";
        DrawingGlyphRun nestedIsolates = shaper.Shape(nestedIsolatesText.AsSpan(), style);
        Assert.True(StringInfo.ParseCombiningCharacters(nestedIsolatesText).Length == nestedIsolates.Clusters.Length,
            $"Expected all source clusters; got {string.Join(", ", nestedIsolates.Clusters.ToArray().Select(cluster => cluster.CharacterIndex))}.");
        Assert.All(nestedIsolates.Clusters.ToArray(), cluster =>
            Assert.InRange(cluster.CharacterIndex + cluster.CharacterLength, 1, nestedIsolatesText.Length));

        DrawingTextMetrics noBreakSpace = shaper.Measure("A\u00a0A".AsSpan(), style, maxWidth: 13);
        Assert.Equal(1, noBreakSpace.LineCount);

        DrawingGlyphRun punctuation = shaper.Shape("中文、文".AsSpan(), style with { MaxWidth = 13 });
        DrawingTextCluster ideograph = Assert.Single(punctuation.Clusters.ToArray(), cluster => cluster.CharacterIndex == 1);
        DrawingTextCluster comma = Assert.Single(punctuation.Clusters.ToArray(), cluster => cluster.CharacterIndex == 2);
        Assert.Equal(ideograph.LineIndex, comma.LineIndex);
    }

    [Fact]
    public void HarfBuzzShapesArabicJoiningWithAnInstalledOpenTypeFontWhenAvailable()
    {
        foreach (DrawingSystemFont systemFont in DrawingSystemFontCatalog.Discover())
        {
            using TrueTypeFontFace face = systemFont.OpenFace();
            if (!face.TryGetGlyphId(0x628, out _))
            {
                continue;
            }

            using HarfBuzzDrawingTextShaper shaper = new();
            DrawingTextStyle style = new(face, 24, DrawingColor.White);
            DrawingGlyphRun isolated = shaper.Shape("ب".AsSpan(), style);
            DrawingGlyphRun connected = shaper.Shape("بب".AsSpan(), style);
            if (connected.Glyphs.Length != 2 ||
                connected.Glyphs.Span[0].GlyphId == isolated.Glyphs.Span[0].GlyphId ||
                connected.Glyphs.Span[1].GlyphId == isolated.Glyphs.Span[0].GlyphId)
            {
                continue;
            }

            Assert.Equal(1, isolated.Glyphs.Length);
            Assert.Equal(2, connected.Glyphs.Length);
            Assert.All(connected.Glyphs.ToArray(),
                glyph => Assert.NotEqual(isolated.Glyphs.Span[0].GlyphId, glyph.GlyphId));
            return;
        }
    }

    [Fact]
    public void HarfBuzzRunCacheUsesFaceIdentityAndFullStyleAndDisposes()
    {
        using TrueTypeFontFace firstFace = new(CreateMinimalFont());
        using TrueTypeFontFace secondFace = new(CreateMinimalFont());
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle firstStyle = new(firstFace, 20, DrawingColor.White);
        DrawingGlyphRun first = shaper.Shape("AA".AsSpan(), firstStyle);

        Assert.Same(first, shaper.Shape("AA".AsSpan(), firstStyle));
        Assert.Same(first, shaper.Shape(new[] { 'A', 'A' }.AsSpan(), firstStyle));
        DrawingGlyphRun otherFace = shaper.Shape("AA".AsSpan(),
            new DrawingTextStyle(secondFace, 20, DrawingColor.White));
        Assert.NotSame(first, otherFace);
        Assert.Same(secondFace, otherFace.FontFace);
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), firstStyle with { LetterSpacing = 1 }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), firstStyle with { LineHeight = 30 }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), firstStyle with { Alignment = DrawingTextAlignment.Center }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), firstStyle with { Direction = DrawingTextDirection.LeftToRight }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(), firstStyle with { MaxWidth = 40 }));
        Assert.NotSame(first, shaper.Shape("AA".AsSpan(),
            new DrawingTextStyle(firstFace, 20, DrawingColor.Black)));

        shaper.Dispose();
        Assert.Throws<ObjectDisposedException>(() => shaper.Shape("AA".AsSpan(), firstStyle));
    }

    [Fact]
    public void HarfBuzzAlternatingShapeAndMeasureWithFallbackChainAllocateNothingAfterWarmup()
    {
        using TrueTypeFontFace primary = new(CreateMinimalFont());
        using TrueTypeFontFace fallback = new(CreateMinimalFont());
        DrawingFontFallbackChain chain = new(primary, fallback);
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(chain, 20, DrawingColor.White);
        AlternatingShapingAction alternating = new(shaper, style);

        AllocationGate.AssertZeroAllocation(alternating.Invoke, warmupFrames: 600);
    }

    [Fact]
    public void UiSoftwareRasterizerBlendsIntrinsicColorAndClipsToTheRequestedBounds()
    {
        UiPanel root = new() { Width = 4, Height = 4 };
        using UiSurfaceHost host = new(new SurfaceId(781), "ui-raster-pixels", 4, 4, root);
        UiColorRasterTestFontFace colorFace = new([0, 64, 0, 128]);
        Assert.True(colorFace.TryGetGlyphId('A', out uint glyphId));
        DrawingGlyphRun run = new(colorFace, 12,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, colorFace.GetGlyphMetrics(glyphId, 12))]);
        byte[] pixels = new byte[4 * 4 * 4];

        host.GlyphRunRasterizer.DrawGlyphRun(pixels, 4, 4, run, new Vector2(1, 1),
            UiColor.White, new UiRect(1, 1, 1, 1));

        Assert.Equal(new byte[] { 0, 128, 0, 128 }, pixels.AsSpan(20, 4).ToArray());
        Assert.Equal(0, pixels.AsSpan(0, 16).ToArray().Sum(static value => value));
        Assert.Equal(0, pixels.AsSpan(24).ToArray().Sum(static value => value));
        Assert.Equal(1, colorFace.RasterizeCount);

        UiColorRasterTestFontFace paddedFace = new(
            [0, 64, 0, 128, 90, 91, 92, 93, 255, 0, 0, 255])
        {
            RasterHeight = 2,
            RasterRowStride = 8
        };
        Assert.True(paddedFace.TryGetGlyphId('A', out glyphId));
        DrawingGlyphRun paddedRun = new(paddedFace, 12,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, paddedFace.GetGlyphMetrics(glyphId, 12))]);
        Array.Clear(pixels);
        host.GlyphRunRasterizer.DrawGlyphRun(pixels, 4, 4, paddedRun, new Vector2(1, 1),
            UiColor.White, new UiRect(1, 1, 1, 2));
        Assert.Equal(new byte[] { 0, 128, 0, 128 }, pixels.AsSpan(20, 4).ToArray());
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels.AsSpan(36, 4).ToArray());

        UiCoverageRasterTestFontFace coverageFace = new([128]);
        Assert.True(coverageFace.TryGetGlyphId('A', out glyphId));
        run = new DrawingGlyphRun(coverageFace, 12,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, coverageFace.GetGlyphMetrics(glyphId, 12))]);
        Array.Fill(pixels, (byte)0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 2] = 255;
            pixels[i + 3] = 128;
        }

        host.GlyphRunRasterizer.DrawGlyphRun(pixels, 4, 4, run, new Vector2(1, 1),
            new UiColor(255, 0, 0, 128), new UiRect(1, 1, 1, 1));

        Assert.Equal(new byte[] { 102, 0, 153, 160 }, pixels.AsSpan(20, 4).ToArray());
        Assert.Equal(new byte[] { 0, 0, 255, 128 }, pixels.AsSpan(0, 4).ToArray());
        IUiGlyphRunRasterizer rasterizer = host.GlyphRunRasterizer;
        Vector2 drawOrigin = new(1, 1);
        UiColor drawColor = new(255, 0, 0, 128);
        UiRect drawClip = new(1, 1, 1, 1);
        void DrawCachedCoverage() =>
            rasterizer.DrawGlyphRun(pixels, 4, 4, run, drawOrigin, drawColor, drawClip);
        for (int i = 0; i < 10; i++)
        {
            DrawCachedCoverage();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            DrawCachedCoverage();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0, $"Expected cached UI coverage draws to allocate nothing; rasterized={coverageFace.RasterizeCount}, allocated={allocated} B.");

        UiCoverageRasterTestFontFace emptyFace = new([]) { EmptyRaster = true };
        Assert.True(emptyFace.TryGetGlyphId('A', out glyphId));
        DrawingGlyphRun emptyRun = new(emptyFace, 12,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, emptyFace.GetGlyphMetrics(glyphId, 12))]);
        void DrawEmptyRaster() =>
            rasterizer.DrawGlyphRun(pixels, 4, 4, emptyRun, drawOrigin, drawColor, drawClip);
        for (int i = 0; i < 10; i++)
        {
            DrawEmptyRaster();
        }
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            DrawEmptyRaster();
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0, $"Expected cached empty rasters to allocate nothing; rasterized={emptyFace.RasterizeCount}, allocated={allocated} B.");

        UiRasterTestFontFace whitespaceFace = new([]) { EmptyRaster = true };
        DrawingGlyphRun whitespaceRun = new BasicDrawingTextShaper().Shape(" ".AsSpan(),
            new DrawingTextStyle(whitespaceFace, 12, DrawingColor.White));
        void DrawWhitespace() =>
            rasterizer.DrawGlyphRun(pixels, 4, 4, whitespaceRun, drawOrigin, drawColor, drawClip);
        AllocationGate.AssertZeroAllocation(DrawWhitespace, warmupFrames: 100, measuredFrames: 100);
        Assert.Equal(1, whitespaceFace.RasterizeCount);

        UiCoverageRasterTestFontFace visible = new([255]);
        DrawingGlyphRun unmeasured = new(visible, 12, [new DrawingPositionedGlyph('A', Vector2.Zero, default)]);
        Array.Clear(pixels);
        rasterizer.DrawGlyphRun(pixels, 4, 4, unmeasured, Vector2.One, new UiColor(255, 0, 0, 255));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels.AsSpan(20, 4).ToArray());
    }

    [Fact]
    public void UiRasterizerHonorsCapabilitiesAndTriesUnclassifiedColorBeforeCoverage()
    {
        UiPanel root = new() { Width = 4, Height = 4 };
        using UiSurfaceHost host = new(new SurfaceId(786), "ui-raster-capabilities", 4, 4, root);
        UiRasterTestFontFace face = new([128])
        {
            RasterCapabilities =
                DrawingFontRasterCapabilities.GrayscaleCoverage |
                DrawingFontRasterCapabilities.PremultipliedColor
        };
        Assert.True(face.TryGetGlyphId('A', out uint glyphId));
        DrawingGlyphRun run = new(face, 12,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, face.GetGlyphMetrics(glyphId, 12))]);

        host.GlyphRunRasterizer.DrawGlyphRun(new byte[64], 4, 4, run, Vector2.Zero, UiColor.White);

        Assert.Equal(2, face.RasterizeCount);
        Assert.Equal(1, face.ColorRasterizeCount);
        Assert.Equal(DrawingFontHintingMode.None, face.LastRasterizedVariant.Hinting);
        Assert.Equal(DrawingPixelFormat.A8Unorm, face.LastRasterizedVariant.PixelFormat);
    }

    [Fact]
    public void UiSoftwareRasterizerFallsBackToVariationAwareOutlinesAndResolvesFallbackGlyphs()
    {
        UiPanel root = new() { Width = 48, Height = 24 };
        using UiSurfaceHost host = new(new SurfaceId(782), "ui-raster-fallback", 48, 24, root);
        UiCoverageRasterTestFontFace rasterFace = new([255]) { FailRasterization = true };
        Assert.True(rasterFace.TryGetGlyphId('A', out uint glyphId));
        DrawingGlyphRun failedRasterRun = new(rasterFace, 14,
            [new DrawingPositionedGlyph(glyphId, Vector2.Zero, rasterFace.GetGlyphMetrics(glyphId, 14))]);
        byte[] pixels = new byte[48 * 24 * 4];
        host.GlyphRunRasterizer.DrawGlyphRun(pixels, 48, 24, failedRasterRun, new Vector2(4, 18), UiColor.White);
        Assert.Contains(pixels, static value => value != 0);
        Assert.Equal(1, rasterFace.RasterizeCount);

        using TrueTypeFontFace primary = new(CreateMinimalFont());
        UiCoverageRasterTestFontFace fallback = new([255]);
        DrawingFontFallbackChain chain = new(primary, fallback);
        DrawingFontVariations variations = new([new DrawingFontVariation(Tag("wdth"), 80)]);
        DrawingGlyphRun fallbackRun = new BasicDrawingTextShaper().Shape("B".AsSpan(),
            new DrawingTextStyle(chain, 14, DrawingColor.White) { Variations = variations });
        Array.Clear(pixels);
        host.GlyphRunRasterizer.DrawGlyphRun(pixels, 48, 24, fallbackRun, new Vector2(4, 18), UiColor.White);
        Assert.Equal((uint)'B', fallback.LastRasterizedGlyph);
        Assert.Same(variations, fallback.LastRasterizedVariant.Variations);
        Assert.Contains(pixels, static value => value != 0);
    }

    [Fact]
    public void FreeTypeHarfBuzzRetainedUiRendersSemanticsSelectionAndWarmsWithoutAllocations()
    {
        byte[]? fontData = LoadInstalledFontData();
        if (fontData is null)
        {
            return;
        }

        using FreeTypeFontFace face = new(fontData);
        using HarfBuzzDrawingTextShaper shaper = new();
        UiPanel root = new() { Width = 160, Height = 48 };
        UiSelectableText text = new("A A")
        {
            FontFace = face,
            FontSize = 24,
            Width = 144,
            Height = 42,
            TextColor = UiColor.Red,
            AccessibleValue = "A A",
            Id = "face-backed-text"
        };
        root.AddChild(text);
        using UiSurfaceHost host = new(new SurfaceId(783), "freetype-harfbuzz-ui", 160, 48, root)
        {
            TextShaper = shaper
        };

        Assert.True(host.UpdateAndRender());
        DrawingGlyphRun shaped = shaper.Shape(text.Text.AsSpan(),
            new DrawingTextStyle(face, text.FontSize, DrawingColor.White));
        Assert.Equal(3, shaped.Clusters.Length);
        Assert.Equal("A A", host.Semantics.Root!.Children.Single().Value);
        Assert.Equal("face-backed-text", host.Semantics.Root.Children.Single().Id);
        byte[] beforeSelection = host.Surface.ReadRgba8Pixels().ToArray();
        UiRect textRegion = text.LayoutRect;
        Assert.True(ContainsRgbaPixel(beforeSelection, 160, 48, textRegion, UiColor.Red),
            "The rendered text did not contain a fully covered red glyph pixel.");

        var dragStart = new SurfacePointerEvent(SurfacePointerEventKind.Down,
            text.LayoutRect.X + 2, text.LayoutRect.Y + 10, MouseButton.Left);
        var dragMove = new SurfacePointerEvent(SurfacePointerEventKind.Move,
            text.LayoutRect.X + 26, text.LayoutRect.Y + 10);
        var dragEnd = new SurfacePointerEvent(SurfacePointerEventKind.Up,
            text.LayoutRect.X + 26, text.LayoutRect.Y + 10, MouseButton.Left);
        host.Surface.HandlePointerEvent(in dragStart);
        host.Surface.HandlePointerEvent(in dragMove);
        host.Surface.HandlePointerEvent(in dragEnd);
        Assert.True(text.SelectionLength > 0);
        Assert.True(host.UpdateAndRender());
        byte[] afterSelection = host.Surface.ReadRgba8Pixels().ToArray();
        Span<DrawingRect> selectionRects = stackalloc DrawingRect[8];
        int selectionRectCount = shaped.GetSelectionRects(text.SelectionStart, text.SelectionLength, selectionRects);
        Assert.True(selectionRectCount > 0);
        int textOriginX = (int)MathF.Floor(text.LayoutRect.X + text.Padding.Left);
        int baselineY = (int)MathF.Floor(text.LayoutRect.Y + text.Padding.Top) +
            (int)MathF.Ceiling(text.FontFace.Ascent * text.FontSize / text.FontFace.UnitsPerEm);
        bool selectionPixelFound = false;
        int changedPixels = 0;
        for (int i = 0; i < selectionRectCount; i++)
        {
            DrawingRect range = selectionRects[i];
            UiRect region = new(
                textOriginX + range.X,
                baselineY + range.Y,
                range.Width,
                range.Height);
            selectionPixelFound |= ContainsRgbaPixel(afterSelection, 160, 48, region, text.SelectionColor);
            changedPixels += CountDifferentPixels(beforeSelection, afterSelection, 160, 48, region);
        }

        Assert.True(selectionPixelFound, "The selected text region did not contain the exact selection RGBA color.");
        Assert.True(changedPixels > 0, "The selected text region did not change from the unselected frame.");

        void ForceRetainedUiRedraw()
        {
            host.Root.MarkVisualDirty();
            Assert.True(host.UpdateAndRender());
        }

        AllocationGate.AssertZeroAllocation(ForceRetainedUiRedraw, warmupFrames: 600, measuredFrames: 100);
    }

    [Fact]
    public void UiRendererDoesNotReverseRunsFromBidiAwareShapersAgain()
    {
        UiPanel root = new() { Width = 48, Height = 24, FlowDirection = FlowDirection.RightToLeft };
        UiText text = new("A") { Width = 24, Height = 20 };
        root.AddChild(text);
        using UiSurfaceHost host = new(new SurfaceId(773), "bidi-shaper", 48, 24, root);
        BidiAwareTestShaper shaper = new();
        CapturingGlyphRunRasterizer rasterizer = new();
        host.TextShaper = shaper;
        host.GlyphRunRasterizer = rasterizer;

        host.UpdateAndRender();

        Assert.NotNull(shaper.LastRun);
        Assert.Same(shaper.LastRun, rasterizer.LastRun);
    }

    [Fact]
    public void UiRightToLeftMirroringPreservesShapedRunVariations()
    {
        UiPanel root = new() { Width = 48, Height = 24, FlowDirection = FlowDirection.RightToLeft };
        UiText text = new("A") { Width = 24, Height = 20 };
        root.AddChild(text);
        using UiSurfaceHost host = new(new SurfaceId(774), "variation-mirror", 48, 24, root);
        DrawingFontVariations variations = new([new DrawingFontVariation(Tag("wght"), 625)]);
        VariationUiTestShaper shaper = new(variations);
        CapturingGlyphRunRasterizer rasterizer = new();
        host.TextShaper = shaper;
        host.GlyphRunRasterizer = rasterizer;

        host.UpdateAndRender();

        Assert.NotNull(rasterizer.LastRun);
        Assert.Same(variations, rasterizer.LastRun!.Variations);
    }

    [Fact]
    public void UiTextVariationChangesInvalidateTheRetainedGlyphRun()
    {
        UiPanel root = new() { Width = 48, Height = 24 };
        UiText text = new("A") { Width = 40, Height = 20 };
        root.AddChild(text);
        using UiSurfaceHost host = new(new SurfaceId(784), "variation-invalidation", 48, 24, root);
        DrawingFontVariations firstVariations = new([new DrawingFontVariation(Tag("wght"), 450)]);
        DrawingFontVariations secondVariations = new([new DrawingFontVariation(Tag("wght"), 700)]);
        text.Variations = firstVariations;
        CapturingGlyphRunRasterizer rasterizer = new();
        host.GlyphRunRasterizer = rasterizer;

        Assert.True(host.UpdateAndRender());
        DrawingGlyphRun firstRun = Assert.IsType<DrawingGlyphRun>(rasterizer.LastRun);
        Assert.Same(firstVariations, firstRun.Variations);

        text.Variations = secondVariations;
        Assert.True(host.UpdateAndRender());
        DrawingGlyphRun secondRun = Assert.IsType<DrawingGlyphRun>(rasterizer.LastRun);
        Assert.NotSame(firstRun, secondRun);
        Assert.Same(secondVariations, secondRun.Variations);
    }

    [Fact]
    public void UiRasterizerCanBeSwappedAndRestoredWithoutDisposingTheDefault()
    {
        UiPanel root = new() { Width = 48, Height = 24 };
        root.AddChild(new UiText("A") { Width = 40, Height = 20 });
        using UiSurfaceHost host = new(new SurfaceId(785), "rasterizer-restore", 48, 24, root);
        IUiGlyphRunRasterizer defaultRasterizer = host.GlyphRunRasterizer;
        CapturingGlyphRunRasterizer customRasterizer = new();

        host.GlyphRunRasterizer = customRasterizer;
        Assert.True(host.UpdateAndRender());
        Assert.NotNull(customRasterizer.LastRun);

        host.GlyphRunRasterizer = defaultRasterizer;
        Assert.Same(defaultRasterizer, host.GlyphRunRasterizer);
        Assert.True(host.UpdateAndRender());
    }

    [Fact]
    public void ShaperDoesNotWrapAnOverflowingSpaceOntoItsOwnLine()
    {
        VectorBuiltinFontFace face = new();
        BasicDrawingTextShaper shaper = new();
        DrawingTextMetrics measured = shaper.Measure("hello world".AsSpan(),
            new DrawingTextStyle(face, 1000, DrawingColor.White), maxWidth: 3300);

        Assert.Equal(2, measured.LineCount);
    }

    [Fact]
    public void NestedFallbackChainsResolveGlyphMetricsAndOutlines()
    {
        using TrueTypeFontFace primary = new(CreateMinimalFont());
        VectorBuiltinFontFace fallback = new();
        DrawingFontFallbackChain nested = new(new DrawingFontFallbackChain(primary, fallback));

        Assert.Equal(2, nested.FaceCount);
        Assert.True(nested.TryGetGlyphId('B', out uint glyphId));
        Assert.Equal(2u, glyphId >> 24);
        Assert.Equal(fallback.GetGlyphMetrics('B', 10).Advance, nested.GetGlyphMetrics(glyphId, 10).Advance);
        DrawingPathBuilder builder = new();
        Assert.True(nested.TryGetGlyphOutline(glyphId, 10, builder));
        Assert.NotEmpty(builder.Build().Verbs.ToArray());
    }

    [Fact]
    public void GlyphCacheReportsHitsMissesCoverageAndEvictsLeastRecentlyUsed()
    {
        VectorBuiltinFontFace face = new();
        using DrawingGlyphCache cache = new(1);
        int creates = 0;
        DrawingPath? Create(float quantizedSize)
        {
            creates++;
            DrawingPathBuilder builder = new();
            face.TryGetGlyphOutline('A', quantizedSize, builder);
            return builder.Build();
        }
        DrawingPath? first = cache.GetOrCreateOutline(face, 'A', 12, Create);
        Assert.Same(first, cache.GetOrCreateOutline(face, 'A', 12, Create));
        Assert.Equal(1, creates);
        Assert.Equal(1, cache.CacheMisses);
        Assert.Equal(1, cache.CacheHits);
        cache.StoreCoverage(face, 'A', 12, [1, 2, 3]);
        Span<byte> coverage = stackalloc byte[3];
        Assert.True(cache.TryGetCoverage(face, 'A', 12, coverage, out int written));
        Assert.Equal(3, written);
        Assert.Equal(new byte[] { 1, 2, 3 }, coverage.ToArray());
        int meshCreations = 0;
        DrawingMesh2D? mesh = cache.GetOrCreateMesh(face, 'A', 12, () =>
        {
            meshCreations++;
            return DrawingPathTessellator.TessellateFill(first!);
        });
        Assert.Same(mesh, cache.GetOrCreateMesh(face, 'A', 12, () => throw new InvalidOperationException()));
        Assert.Equal(1, meshCreations);
        cache.GetOrCreateOutline(face, 'B', 12, Create);
        Assert.Equal(1, cache.Count);
        Assert.False(cache.TryGetOutline(face, 'A', 12, out _));
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.CacheHits);
        Assert.Equal(0, cache.CacheMisses);
    }

    [Fact]
    public void GlyphCacheCanRecognizeCachedEmptyOutlines()
    {
        VectorBuiltinFontFace face = new();
        using DrawingGlyphCache cache = new();
        int creates = 0;
        DrawingGlyphCacheVariant variant = DrawingGlyphCacheVariant.Default;

        Assert.Null(cache.GetOrCreateOutline(face, ' ', 12, variant, _ =>
        {
            creates++;
            return null;
        }));
        Assert.True(cache.TryGetCachedOutline(face, ' ', 12, variant, out DrawingPath? cached));
        Assert.Null(cached);
        Assert.False(cache.TryGetOutline(face, ' ', 12, variant, out _));
        Assert.Equal(1, creates);
    }

    [Fact]
    public void GlyphCacheSeparatesRasterVariantsAndResolvesCompositeGlyphsToTheirChildFace()
    {
        using TrueTypeFontFace missingPrimary = new(CreateMinimalFont());
        VectorBuiltinFontFace child = new();
        DrawingFontFallbackChain composite = new(missingPrimary, child);
        Assert.True(composite.TryGetGlyphId('B', out uint compositeGlyph));
        Assert.True(composite.TryResolveGlyph(compositeGlyph, out IDrawingFontFace? resolved, out uint localId));
        Assert.Same(child, resolved);
        Assert.Equal((uint)'B', localId);
        Assert.False(composite.TryResolveGlyph(0, out _, out _));
        DrawingGlyphCacheVariant variant = new(DrawingFontHintingMode.Normal,
            DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
            fractionalOffset: new Vector2(0.25f, 0), variations: new DrawingFontVariations(
                [new DrawingFontVariation(Tag("wght"), 600)]));
        byte[] sourcePixels = [1, 2, 3, 4, 5, 6, 7, 8];
        DrawingGlyphRasterInfo info = new(2, 1, 8, DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Premultiplied, new Vector2(-1, -8),
            child.GetGlyphMetrics('B', 12));
        using DrawingGlyphCache cache = new(2);
        cache.StoreRaster(composite, compositeGlyph, 12, variant,
            new DrawingGlyphRaster(sourcePixels, info));
        sourcePixels[0] = 99;
        Assert.Throws<ArgumentException>(() => cache.StoreRaster(composite, compositeGlyph, 12,
            variant, new DrawingGlyphRaster(new byte[8],
                new DrawingGlyphRasterInfo(2, 1, 8, DrawingPixelFormat.Rgba8Unorm,
                    DrawingAlphaMode.Straight, new Vector2(-1, -8), info.Metrics))));

        bool found = false;
        DrawingGlyphRaster raster = default;
        AllocationGate.AssertZeroAllocation(() =>
        {
            found = cache.TryGetRaster(child, 'B', 12, variant, out raster);
        }, warmupFrames: 100, measuredFrames: 100);

        Assert.True(found);
        Assert.Equal((byte)1, raster.Pixels.Span[0]);
        Assert.Equal(8, raster.Info.RowStrideBytes);
        Assert.Equal(DrawingAlphaMode.Premultiplied, raster.Info.AlphaMode);
        Assert.False(cache.TryGetRaster(child, 'B', 12,
            new DrawingGlyphCacheVariant(DrawingFontHintingMode.Light,
                DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
                new Vector2(0.25f, 0), variant.Variations), out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawingGlyphRasterInfo(
            3, 1, 8, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
            Vector2.Zero, default));
        Assert.Throws<ArgumentException>(() => new DrawingGlyphRaster(new byte[3], info));
    }

    [Fact]
    public void GlyphCacheRasterizesOnMissAndUsesOutputStrideAndBearingOnlyAsMetadata()
    {
        RasterTestFontFace face = new();
        DrawingGlyphCacheVariant variant = new(DrawingFontHintingMode.Light,
            DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied,
            fractionalOffset: new Vector2(0.5f, 0.25f));
        using DrawingGlyphCache cache = new(2);
        face.FailRasterization = true;
        Assert.False(cache.TryGetOrRasterize(face, 'A', 12, variant, out _));
        Assert.Equal(0, cache.Count);
        face.FailRasterization = false;
        Assert.True(cache.TryGetOrRasterize(face, 'A', 12, variant, out DrawingGlyphRaster created));
        Assert.Equal(2, face.RasterizeCount);
        Assert.Equal(12, face.LastRasterizedSize);
        Assert.Equal(new Vector2(0.5f, 0.25f), face.LastVariant.FractionalOffset);
        Assert.Equal(8, created.Info.RowStrideBytes);
        Assert.Equal(new Vector2(-2, -9), created.Info.Origin);

        DrawingGlyphRaster cached = default;
        bool hit = false;
        AllocationGate.AssertZeroAllocation(() =>
        {
            hit = cache.TryGetOrRasterize(face, 'A', 12, variant, out cached);
        }, warmupFrames: 100, measuredFrames: 100);

        Assert.True(hit);
        Assert.Equal(created.Pixels.ToArray(), cached.Pixels.ToArray());
        Assert.Equal(2, face.RasterizeCount);
        Assert.Equal(
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage |
                DrawingFontRasterCapabilities.PremultipliedColor,
            face.RasterCapabilities);
    }

    [Fact]
    public void GlyphCacheStoreRasterUpdatesAnExistingEntry()
    {
        RasterTestFontFace face = new();
        DrawingGlyphCacheVariant variant = new(DrawingFontHintingMode.Normal,
            DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied);
        using DrawingGlyphCache cache = new();
        DrawingGlyphMetrics metrics = face.GetGlyphMetrics('A', 12);
        DrawingGlyphRasterInfo info = new(1, 1, 4, variant.PixelFormat, variant.AlphaMode,
            Vector2.Zero, metrics);
        cache.StoreRaster(face, 'A', 12, variant,
            new DrawingGlyphRaster(new byte[] { 1, 2, 3, 4 }, info));
        cache.StoreRaster(face, 'A', 12, variant,
            new DrawingGlyphRaster(new byte[] { 5, 6, 7, 8 }, info));

        Assert.True(cache.TryGetOrRasterize(face, 'A', 12, variant, out DrawingGlyphRaster raster));
        Assert.Equal(new byte[] { 5, 6, 7, 8 }, raster.Pixels.ToArray());
        Assert.Equal(0, face.RasterizeCount);
    }

    [Fact]
    public void VariableFallbackFaceReceivesRunVariationCoordinates()
    {
        RecordingVariableFontFace face = new();
        DrawingFontFallbackChain chain = new(face);
        DrawingFontVariations variations = new([new DrawingFontVariation(Tag("wdth"), 75)]);
        Assert.True(chain.TryGetGlyphId('A', out uint glyphId));

        DrawingGlyphMetrics metrics = chain.GetGlyphMetrics(glyphId, 20, variations);
        Assert.Equal(75, face.LastVariations?.Coordinates[0].Value);
        Assert.True(chain.TryGetGlyphOutline(glyphId, 20, variations, new DrawingPathBuilder()));
        Assert.Same(variations, face.LastVariations);
        Assert.Equal(75, metrics.Advance);
        DrawingGlyphRun run = new BasicDrawingTextShaper().Shape("A".AsSpan(),
            new DrawingTextStyle(chain, 20, DrawingColor.White) { Variations = variations });
        Assert.Equal(75, run.Glyphs.Span[0].Metrics.Advance);
        Assert.Same(variations, run.Variations);
    }

    [Fact]
    public void SoftwareDrawingCachesDistinctVariableGlyphShapes()
    {
        RecordingVariableFontFace face = new();
        BasicDrawingTextShaper shaper = new();
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(32, 32);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        foreach (int width in new[] { 8, 16, 8 })
        {
            DrawingFontVariations variations = new([new DrawingFontVariation(Tag("wdth"), width)]);
            DrawingGlyphRun run = shaper.Shape("A".AsSpan(),
                new DrawingTextStyle(face, 20, DrawingColor.White) { Variations = variations });
            canvas.Clear(DrawingColor.Transparent);
            canvas.DrawGlyphRun(run, new Vector2(0, 20), DrawingBrush.Solid(DrawingColor.White));
            Assert.NotEqual(0, target.Image.Buffer.Span[(16 * 32 + width - 1) * 4 + 3]);
            Assert.Equal(0, target.Image.Buffer.Span[(16 * 32 + width) * 4 + 3]);
        }
        Assert.Equal(2, device.GlyphCache.Count);
    }

    [Fact]
    public void GlyphCacheEnforcesBoundsIdentityAndDisposedFailures()
    {
        VectorBuiltinFontFace firstFace = new();
        VectorBuiltinFontFace secondFace = new();
        using DrawingGlyphCache cache = new(1);
        DrawingPath firstPath = new DrawingPathBuilder().Build();
        DrawingPath secondPath = new DrawingPathBuilder().Build();
        Assert.Same(firstPath, cache.GetOrCreateOutline(firstFace, 'A', 12, _ => firstPath));
        Assert.Same(secondPath, cache.GetOrCreateOutline(secondFace, 'A', 12, _ => secondPath));
        Assert.False(cache.TryGetOutline(firstFace, 'A', 12, out _));
        Assert.True(cache.TryGetOutline(secondFace, 'A', 12, out DrawingPath? cached));
        Assert.Same(secondPath, cached);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            cache.GetOrCreateOutline(firstFace, 'A', float.PositiveInfinity, _ => firstPath));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawingGlyphCache(0));
        Assert.Throws<InvalidOperationException>(() =>
            cache.GetOrCreateOutline(firstFace, 'A', 12, _ => throw new InvalidOperationException()));
        Assert.False(cache.TryGetOutline(firstFace, 'A', 12, out _));
        Assert.Same(firstPath, cache.GetOrCreateOutline(firstFace, 'A', 12, _ => firstPath));
        cache.Dispose();
        Assert.Throws<ObjectDisposedException>(() =>
            cache.TryGetOutline(secondFace, 'A', 12, out _));
    }

    internal static byte[] CreateMinimalFont()
    {
        Dictionary<string, byte[]> tables = new(StringComparer.Ordinal)
        {
            ["cmap"] = CreateCmap(),
            ["glyf"] = CreateGlyphData(),
            ["head"] = CreateHead(),
            ["hhea"] = CreateHhea(),
            ["hmtx"] = CreateHmtx(),
            ["kern"] = CreateKern(),
            ["loca"] = CreateLoca(),
            ["maxp"] = CreateMaxp(),
            ["name"] = CreateName()
        };
        string[] names = tables.Keys.Order(StringComparer.Ordinal).ToArray();
        int tableStart = 12 + names.Length * 16;
        int total = tableStart;
        foreach (string name in names)
        {
            total = Align4(total + tables[name].Length);
        }

        byte[] font = new byte[total];
        WriteU32(font, 0, 0x00010000);
        WriteU16(font, 4, (ushort)names.Length);
        int offset = tableStart;
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            byte[] data = tables[name];
            int record = 12 + i * 16;
            WriteU32(font, record, Tag(name));
            WriteU32(font, record + 8, (uint)offset);
            WriteU32(font, record + 12, (uint)data.Length);
            data.CopyTo(font, offset);
            offset = Align4(offset + data.Length);
        }
        return font;
    }

    private static byte[] CreateFontCollection(byte[] font)
    {
        int firstOffset = 20;
        int secondOffset = (firstOffset + font.Length + 3) & ~3;
        byte[] collection = new byte[secondOffset + font.Length];
        WriteU32(collection, 0, Tag("ttcf"));
        WriteU32(collection, 4, 0x00010000);
        WriteU32(collection, 8, 2);
        WriteU32(collection, 12, (uint)firstOffset);
        WriteU32(collection, 16, (uint)secondOffset);
        font.CopyTo(collection, firstOffset);
        font.CopyTo(collection, secondOffset);
        PatchCollectionFaceOffsets(collection, firstOffset, font.Length);
        PatchCollectionFaceOffsets(collection, secondOffset, font.Length);
        return collection;
    }

    private static void PatchCollectionFaceOffsets(Span<byte> collection, int faceOffset, int fontLength)
    {
        int tableCount = BinaryPrimitives.ReadUInt16BigEndian(collection.Slice(faceOffset + 4, 2));
        for (int i = 0; i < tableCount; i++)
        {
            int record = faceOffset + 12 + i * 16;
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(collection.Slice(record + 8, 4));
            if (offset >= fontLength)
            {
                throw new InvalidOperationException("Synthetic font table offset is invalid.");
            }
            WriteU32(collection, record + 8, checked((uint)(faceOffset + offset)));
        }
    }

    private static byte[] CreateHead()
    {
        byte[] data = new byte[54];
        WriteU32(data, 0, 0x00010000);
        WriteU32(data, 12, 0x5f0f3cf5);
        WriteU16(data, 18, 1000);
        WriteU16(data, 36, 0);
        WriteU16(data, 38, 0);
        WriteU16(data, 40, 600);
        WriteU16(data, 42, 700);
        WriteU16(data, 50, 1);
        return data;
    }

    private static byte[] CreateHhea()
    {
        byte[] data = new byte[36];
        WriteU32(data, 0, 0x00010000);
        WriteU16(data, 4, 800);
        WriteU16(data, 6, unchecked((ushort)-200));
        WriteU16(data, 8, 200);
        WriteU16(data, 34, 3);
        return data;
    }

    private static byte[] CreateMaxp()
    {
        byte[] data = new byte[6];
        WriteU32(data, 0, 0x00010000);
        WriteU16(data, 4, 3);
        return data;
    }

    private static byte[] CreateHmtx()
    {
        byte[] data = new byte[12];
        WriteU16(data, 0, 500);
        WriteU16(data, 4, 600);
        WriteU16(data, 8, 600);
        return data;
    }

    private static byte[] CreateLoca()
    {
        byte[] data = new byte[16];
        WriteU32(data, 8, 34);
        WriteU32(data, 12, 52);
        return data;
    }

    private static byte[] CreateGlyphData()
    {
        byte[] data = new byte[52];
        WriteU16(data, 0, 1);
        WriteU16(data, 2, 0);
        WriteU16(data, 4, 0);
        WriteU16(data, 6, 500);
        WriteU16(data, 8, 700);
        WriteU16(data, 10, 3);
        WriteU16(data, 12, 0);
        data[14] = data[15] = data[16] = data[17] = 1;
        WriteI16(data, 18, 0);
        WriteI16(data, 20, 500);
        WriteI16(data, 22, 0);
        WriteI16(data, 24, -500);
        WriteI16(data, 26, 0);
        WriteI16(data, 28, 0);
        WriteI16(data, 30, 700);
        WriteI16(data, 32, 0);
        WriteU16(data, 34, unchecked((ushort)-1));
        WriteU16(data, 36, 100);
        WriteU16(data, 38, 0);
        WriteU16(data, 40, 600);
        WriteU16(data, 42, 700);
        WriteU16(data, 44, 3);
        WriteU16(data, 46, 1);
        WriteI16(data, 48, 100);
        WriteI16(data, 50, 0);
        return data;
    }

    private static byte[] CreateCmap()
    {
        byte[] data = new byte[212];
        WriteU16(data, 2, 2);
        WriteU16(data, 4, 3);
        WriteU16(data, 6, 1);
        WriteU32(data, 8, 20);
        WriteU16(data, 12, 3);
        WriteU16(data, 14, 10);
        WriteU32(data, 16, 52);
        WriteU16(data, 20, 4);
        WriteU16(data, 22, 32);
        WriteU16(data, 26, 4);
        WriteU16(data, 28, 4);
        WriteU16(data, 30, 1);
        WriteU16(data, 32, 0);
        WriteU16(data, 34, 65);
        WriteU16(data, 36, 0xffff);
        WriteU16(data, 40, 65);
        WriteU16(data, 42, 0xffff);
        WriteU16(data, 44, unchecked((ushort)-64));
        WriteU16(data, 46, 1);
        WriteU16(data, 52, 12);
        WriteU32(data, 56, 160);
        WriteU32(data, 64, 12);
        WriteCmapGroup(data, 68, 0x28);
        WriteCmapGroup(data, 80, 0x29);
        WriteU32(data, 92, '0');
        WriteU32(data, 96, '9');
        WriteU32(data, 100, 1);
        WriteCmapGroup(data, 104, 65);
        WriteCmapGroup(data, 116, 0x5d0);
        WriteCmapGroup(data, 128, 0x5d1);
        WriteCmapGroup(data, 140, 0x627);
        WriteCmapGroup(data, 152, 0x628);
        WriteCmapGroup(data, 164, 0x3001);
        WriteCmapGroup(data, 176, 0x4e2d);
        WriteCmapGroup(data, 188, 0x6587);
        WriteCmapGroup(data, 200, 0x1f600);
        return data;
    }

    private static byte[] CreateKern()
    {
        byte[] data = new byte[24];
        WriteU16(data, 2, 1);
        WriteU16(data, 6, 20);
        WriteU16(data, 8, 1);
        WriteU16(data, 10, 1);
        WriteU16(data, 12, 6);
        WriteU32(data, 18, 0x00010001);
        WriteI16(data, 22, -50);
        return data;
    }

    private static byte[] CreateName()
    {
        byte[] family = Encoding.BigEndianUnicode.GetBytes("Test Sans");
        byte[] data = new byte[18 + family.Length];
        WriteU16(data, 2, 1);
        WriteU16(data, 4, 18);
        WriteU16(data, 6, 3);
        WriteU16(data, 8, 1);
        WriteU16(data, 10, 0x0409);
        WriteU16(data, 12, 1);
        WriteU16(data, 14, (ushort)family.Length);
        WriteU16(data, 16, 0);
        family.CopyTo(data, 18);
        return data;
    }

    private static uint Tag(string name) =>
        ((uint)name[0] << 24) | ((uint)name[1] << 16) | ((uint)name[2] << 8) | name[3];

    private static DrawingSystemFont? FindLatinFont()
        => DrawingSystemFontCatalog.Discover().FirstOrDefault(static font =>
        {
            using TrueTypeFontFace face = font.OpenFace();
            return face.TryGetGlyphId('A', out uint glyph) && glyph != 0 &&
                face.TryGetGlyphId(' ', out uint space) && space != 0;
        });

    private static byte[]? LoadInstalledFontData()
    {
        string? configuredPath = Environment.GetEnvironmentVariable("AIBOU_TEST_FONT_PATH");
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return File.ReadAllBytes(configuredPath);
        }

        DrawingSystemFont? systemFont = FindLatinFont();
        if (systemFont is null)
        {
            return null;
        }

        using TrueTypeFontFace face = systemFont.OpenFace();
        return face.OpenTypeData.ToArray();
    }

    private static bool ContainsRgbaPixel(
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        UiRect region,
        UiColor color)
    {
        int x0 = Math.Clamp((int)MathF.Floor(region.X), 0, width);
        int y0 = Math.Clamp((int)MathF.Floor(region.Y), 0, height);
        int x1 = Math.Clamp((int)MathF.Ceiling(region.Right), 0, width);
        int y1 = Math.Clamp((int)MathF.Ceiling(region.Bottom), 0, height);
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int offset = ((y * width) + x) * 4;
                if (pixels[offset] == color.R && pixels[offset + 1] == color.G &&
                    pixels[offset + 2] == color.B && pixels[offset + 3] == color.A)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int CountDifferentPixels(
        ReadOnlySpan<byte> first,
        ReadOnlySpan<byte> second,
        int width,
        int height,
        UiRect region)
    {
        int x0 = Math.Clamp((int)MathF.Floor(region.X), 0, width);
        int y0 = Math.Clamp((int)MathF.Floor(region.Y), 0, height);
        int x1 = Math.Clamp((int)MathF.Ceiling(region.Right), 0, width);
        int y1 = Math.Clamp((int)MathF.Ceiling(region.Bottom), 0, height);
        int changed = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int offset = ((y * width) + x) * 4;
                if (!first.Slice(offset, 4).SequenceEqual(second.Slice(offset, 4)))
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    private static void WriteCmapGroup(Span<byte> data, int offset, uint codePoint)
    {
        WriteU32(data, offset, codePoint);
        WriteU32(data, offset + 4, codePoint);
        WriteU32(data, offset + 8, 1);
    }
    private static int Align4(int value) => (value + 3) & ~3;
    private static void WriteU16(Span<byte> data, int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(data.Slice(offset, 2), value);
    private static void WriteI16(Span<byte> data, int offset, short value) => BinaryPrimitives.WriteInt16BigEndian(data.Slice(offset, 2), value);
    private static void WriteU32(Span<byte> data, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.Slice(offset, 4), value);

    private sealed class VariationUiTestShaper(DrawingFontVariations variations) : IDrawingTextShaper
    {
        public DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style)
        {
            Assert.True(style.FontFace.TryGetGlyphId('A', out uint glyphId));
            DrawingPositionedGlyph[] glyphs =
            [
                new(glyphId, Vector2.Zero, style.FontFace.GetGlyphMetrics(glyphId, style.FontSize))
            ];
            DrawingTextCluster[] clusters = [new(0, 1, 0, 0, 10)];
            DrawingTextLine[] lines = [new(0, 1, 0, 10, -8, 10)];
            return new DrawingGlyphRun(style.FontFace, style.FontSize, glyphs, clusters, lines, variations);
        }

        public DrawingTextMetrics Measure(
            ReadOnlySpan<char> text,
            in DrawingTextStyle style,
            float maxWidth = float.PositiveInfinity) =>
            new BasicDrawingTextShaper().Measure(text, style, maxWidth);
    }

    private sealed class BidiAwareTestShaper : IDrawingBidiTextShaper
    {
        public DrawingGlyphRun? LastRun { get; private set; }

        public DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style) =>
            LastRun = new BasicDrawingTextShaper().Shape(text, style);

        public DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity) =>
            new BasicDrawingTextShaper().Measure(text, style, maxWidth);
    }

    private sealed class OpenTypeTestFace : IDrawingOpenTypeFontFace, IDisposable
    {
        private readonly TrueTypeFontFace _metricsFace;

        public OpenTypeTestFace(byte[] data, int faceIndex)
        {
            OpenTypeData = data;
            FaceIndex = faceIndex;
            _metricsFace = new TrueTypeFontFace(CreateMinimalFont());
        }

        public ReadOnlyMemory<byte> OpenTypeData { get; }
        public int FaceIndex { get; }
        public string FamilyName => _metricsFace.FamilyName;
        public float UnitsPerEm => _metricsFace.UnitsPerEm;
        public float Ascent => _metricsFace.Ascent;
        public float Descent => _metricsFace.Descent;
        public float LineGap => _metricsFace.LineGap;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) => _metricsFace.TryGetGlyphId(codePoint, out glyphId);
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            _metricsFace.GetGlyphMetrics(glyphId, fontSize);
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) =>
            _metricsFace.TryGetGlyphOutline(glyphId, fontSize, builder);
        public void Dispose() => _metricsFace.Dispose();
    }

    private sealed class RasterTestFontFace : IDrawingRasterFontFace
    {
        private readonly VectorBuiltinFontFace _face = new();

        public int RasterizeCount { get; private set; }
        public bool FailRasterization { get; set; }
        public float LastRasterizedSize { get; private set; }
        public DrawingGlyphCacheVariant LastVariant { get; private set; }
        public DrawingFontRasterCapabilities RasterCapabilities =>
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage |
            DrawingFontRasterCapabilities.PremultipliedColor;
        public string FamilyName => _face.FamilyName;
        public float UnitsPerEm => _face.UnitsPerEm;
        public float Ascent => _face.Ascent;
        public float Descent => _face.Descent;
        public float LineGap => _face.LineGap;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) => _face.TryGetGlyphId(codePoint, out glyphId);
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) => _face.GetGlyphMetrics(glyphId, fontSize);
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) =>
            _face.TryGetGlyphOutline(glyphId, fontSize, builder);

        public bool TryRasterizeGlyph(
            uint glyphId,
            float fontSize,
            DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            RasterizeCount++;
            LastRasterizedSize = fontSize;
            LastVariant = variant;
            if (FailRasterization)
            {
                raster = default;
                return false;
            }

            DrawingGlyphRasterInfo info = new(2, 1, 8, variant.PixelFormat, variant.AlphaMode,
                new Vector2(-2, -9), GetGlyphMetrics(glyphId, fontSize));
            raster = new DrawingGlyphRaster(new byte[8], info);
            return true;
        }
    }

    private class UiRasterTestFontFace(byte[] pixels) : IDrawingRasterFontFace
    {
        private readonly VectorBuiltinFontFace _outlineFace = new();

        public bool FailRasterization { get; set; }
        public bool EmptyRaster { get; set; }
        public int RasterizeCount { get; private set; }
        public int ColorRasterizeCount { get; private set; }
        public uint LastRasterizedGlyph { get; private set; }
        public DrawingGlyphCacheVariant LastRasterizedVariant { get; private set; }
        public DrawingFontRasterCapabilities RasterCapabilities { get; set; } =
            DrawingFontRasterCapabilities.Hinting | DrawingFontRasterCapabilities.GrayscaleCoverage |
            DrawingFontRasterCapabilities.PremultipliedColor;
        public int RasterWidth { get; set; } = 1;
        public int RasterHeight { get; set; } = 1;
        public int RasterRowStride { get; set; }
        public string FamilyName => _outlineFace.FamilyName;
        public float UnitsPerEm => _outlineFace.UnitsPerEm;
        public float Ascent => _outlineFace.Ascent;
        public float Descent => _outlineFace.Descent;
        public float LineGap => _outlineFace.LineGap;
        public bool TryGetGlyphId(int codePoint, out uint glyphId) => _outlineFace.TryGetGlyphId(codePoint, out glyphId);
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            _outlineFace.GetGlyphMetrics(glyphId, fontSize);
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) =>
            _outlineFace.TryGetGlyphOutline(glyphId, fontSize, builder);

        public bool TryRasterizeGlyph(
            uint glyphId,
            float fontSize,
            DrawingGlyphCacheVariant variant,
            out DrawingGlyphRaster raster)
        {
            RasterizeCount++;
            LastRasterizedGlyph = glyphId;
            LastRasterizedVariant = variant;
            if (variant.PixelFormat != DrawingPixelFormat.A8Unorm)
            {
                ColorRasterizeCount++;
            }

            if (FailRasterization)
            {
                raster = default;
                return false;
            }

            if (EmptyRaster)
            {
                raster = new DrawingGlyphRaster(ReadOnlyMemory<byte>.Empty,
                    new DrawingGlyphRasterInfo(0, 0, 0, variant.PixelFormat, variant.AlphaMode,
                        Vector2.Zero, GetGlyphMetrics(glyphId, fontSize)));
                return true;
            }

            int channels = variant.PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4;
            int rowStride = RasterRowStride == 0 ? checked(RasterWidth * channels) : RasterRowStride;
            DrawingGlyphRasterInfo info = new(RasterWidth, RasterHeight, rowStride,
                variant.PixelFormat, variant.AlphaMode, Vector2.Zero, GetGlyphMetrics(glyphId, fontSize));
            int requiredByteLength = RasterHeight == 0 ? 0 :
                checked((RasterHeight - 1) * rowStride + RasterWidth * channels);
            if (pixels.Length < requiredByteLength)
            {
                raster = default;
                return false;
            }

            raster = new DrawingGlyphRaster(pixels, info);
            return true;
        }
    }

    private sealed class UiColorRasterTestFontFace(byte[] pixels) :
        UiRasterTestFontFace(pixels), IDrawingColorGlyphFontFace
    {
        public bool IsColorGlyph(uint glyphId) => true;
    }

    private sealed class UiCoverageRasterTestFontFace(byte[] pixels) :
        UiRasterTestFontFace(pixels), IDrawingColorGlyphFontFace
    {
        public bool IsColorGlyph(uint glyphId) => false;
    }

    private sealed class RecordingVariableFontFace : IDrawingVariableFontFace
    {
        public DrawingFontVariations? LastVariations { get; private set; }
        public string FamilyName => "Variable";
        public float UnitsPerEm => 1000;
        public float Ascent => 800;
        public float Descent => -200;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId)
        {
            glyphId = codePoint == 'A' ? 1u : 0u;
            return glyphId != 0;
        }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) => default;
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize, DrawingFontVariations variations)
        {
            LastVariations = variations;
            return new DrawingGlyphMetrics(variations.Coordinates[0].Value, Vector2.Zero, default);
        }
        public bool TryGetGlyphOutline(
            uint glyphId,
            float fontSize,
            DrawingFontVariations variations,
            DrawingPathBuilder builder)
        {
            LastVariations = variations;
            float width = variations.Coordinates[0].Value;
            builder.AddRect(new DrawingRect(0, -8, width, 8));
            return true;
        }
    }

    private sealed class CapturingGlyphRunRasterizer : IUiGlyphRunRasterizer
    {
        public DrawingGlyphRun? LastRun { get; private set; }

        public void DrawGlyphRun(
            Span<byte> rgba8,
            int surfaceWidth,
            int surfaceHeight,
            DrawingGlyphRun glyphRun,
            Vector2 origin,
            UiColor color,
            UiRect? clip = null) =>
            LastRun = glyphRun;
    }

    private sealed class AlternatingShapingAction(HarfBuzzDrawingTextShaper shaper, DrawingTextStyle style)
    {
        private bool _shapeNext = true;

        public void Invoke()
        {
            if (_shapeNext)
            {
                _ = shaper.Shape("AA".AsSpan(), style);
            }
            else
            {
                _ = shaper.Measure("AA".AsSpan(), style);
            }
            _shapeNext = !_shapeNext;
        }
    }
}
