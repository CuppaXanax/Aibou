using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DrawingMsdfGeneratorTests
{
    [Fact]
    public void RasterizesColoredDistanceFieldsWithCanonicalPaddingAndOrigin()
    {
        TestFontFace face = new();
        DrawingGlyphRaster? generated = DrawingMsdfGenerator.Generate(face, 1, DrawingFontVariations.Empty);

        Assert.NotNull(generated);
        DrawingGlyphRaster raster = generated.Value;
        Assert.Equal(DrawingPixelFormat.Rgba8Unorm, raster.Info.PixelFormat);
        Assert.Equal(DrawingAlphaMode.Straight, raster.Info.AlphaMode);
        Assert.Equal(44, raster.Info.Width);
        Assert.Equal(44, raster.Info.Height);
        Assert.Equal(new Vector2(-4, -40), raster.Info.Origin);
        Assert.Equal(new DrawingGlyphMetrics(48, new Vector2(0, -36), new DrawingRect(0, -36, 36, 36)), raster.Info.Metrics);

        int center = (22 * raster.Info.RowStrideBytes) + 22 * 4;
        Assert.True(raster.Pixels.Span[center] > 240);
        Assert.True(raster.Pixels.Span[center + 1] > 240);
        Assert.True(raster.Pixels.Span[center + 2] > 240);
        Assert.Equal(255, raster.Pixels.Span[center + 3]);
        Assert.InRange(SampleMedian(raster, 18, -35.5f), 0.55f, 0.575f);
        Assert.InRange(SampleMedian(raster, 18, -36.5f), 0.425f, 0.45f);
        Assert.InRange(SampleMedian(raster, 18, -0.5f), 0.55f, 0.575f);
        Assert.InRange(SampleMedian(raster, 18, 0.5f), 0.425f, 0.45f);
        Assert.InRange(SampleMedian(raster, 0.5f, -18), 0.55f, 0.575f);
        Assert.InRange(SampleMedian(raster, -0.5f, -18), 0.425f, 0.45f);
        Assert.InRange(SampleMedian(raster, 35.5f, -18), 0.55f, 0.575f);
        Assert.InRange(SampleMedian(raster, 36.5f, -18), 0.425f, 0.45f);
        foreach (float x in new[] { -3f, -2f, 38f, 39f })
        {
            foreach (float y in new[] { -36.5f, -35.5f, -0.5f, 0.5f })
            {
                float median = SampleMedian(raster, x, y);
                Assert.True(median < 0.35f, $"A corner pseudo-distance left a ghost at ({x}, {y}): {median}.");
            }
        }

        bool hasMultipleChannels = false;
        for (int index = 0; index < raster.Pixels.Length / 4; index++)
        {
            int offset = index * 4;
            hasMultipleChannels |= raster.Pixels.Span[offset] != raster.Pixels.Span[offset + 1] ||
                raster.Pixels.Span[offset + 1] != raster.Pixels.Span[offset + 2];
        }
        Assert.True(hasMultipleChannels);

        float[] offsets = [-0.875f, -0.625f, -0.375f, 0.375f, 0.625f, 0.875f];
        foreach (float cornerX in new[] { 0f, 36f })
        {
            foreach (float cornerY in new[] { -36f, 0f })
            {
                foreach (float offsetX in offsets)
                {
                    foreach (float offsetY in offsets)
                    {
                        float x = cornerX + offsetX;
                        float y = cornerY + offsetY;
                        bool inside = x > 0 && x < 36 && y > -36 && y < 0;
                        float median = SampleMedian(raster, x, y);
                        Assert.True(inside == (median > 0.5f),
                            $"Corner mismatch at ({x}, {y}): {median}.");
                    }

                }
            }
        }
    }

    [Fact]
    public void PreservesCurvesAndFillRulesForHolesAndWinding()
    {
        TestFontFace face = new();
        DrawingGlyphRaster? curved = DrawingMsdfGenerator.Generate(face, 2, DrawingFontVariations.Empty);
        Assert.NotNull(curved);
        Assert.Equal(44, curved.Value.Info.Width);

        face.Shape = OutlineShape.EvenOddHole;
        DrawingGlyphRaster? evenOddHole = DrawingMsdfGenerator.Generate(face, 3, DrawingFontVariations.Empty);
        Assert.NotNull(evenOddHole);
        Assert.True(SampleMedian(evenOddHole.Value, 24, -24) < 0.5f);
        Assert.True(SampleMedian(evenOddHole.Value, 4, -24) > 0.5f);

        face.Shape = OutlineShape.NonZeroSameWinding;
        DrawingGlyphRaster? sameWinding = DrawingMsdfGenerator.Generate(face, 4, DrawingFontVariations.Empty);
        Assert.NotNull(sameWinding);
        Assert.True(SampleMedian(sameWinding.Value, 24, -24) > 0.5f);

        face.Shape = OutlineShape.NonZeroReversedHole;
        DrawingGlyphRaster? nonZeroHole = DrawingMsdfGenerator.Generate(face, 5, DrawingFontVariations.Empty);
        Assert.NotNull(nonZeroHole);
        Assert.True(SampleMedian(nonZeroHole.Value, 24, -24) < 0.5f);

        face.Shape = OutlineShape.Concave;
        DrawingGlyphRaster? concave = DrawingMsdfGenerator.Generate(face, 6, DrawingFontVariations.Empty);
        Assert.NotNull(concave);
        Assert.True(SampleMedian(concave.Value, 6, -18) > 0.5f);
        Assert.True(SampleMedian(concave.Value, 24, -18) < 0.5f);

        face.Shape = OutlineShape.CurvedHole;
        DrawingGlyphRaster? curvedHole = DrawingMsdfGenerator.Generate(face, 7, DrawingFontVariations.Empty);
        Assert.NotNull(curvedHole);
        Assert.True(SampleMedian(curvedHole.Value, 24, -24) < 0.5f);
        Assert.True(SampleMedian(curvedHole.Value, 24, -10) > 0.5f);
    }

    [Fact]
    public void RemovesInternalEdgesFromOverlappingNonZeroContours()
    {
        TestFontFace face = new() { Shape = OutlineShape.OverlappingContours };
        DrawingGlyphRaster? overlap = DrawingMsdfGenerator.Generate(face, 8, DrawingFontVariations.Empty);
        Assert.NotNull(overlap);

        Assert.True(SampleMedian(overlap.Value, 16, -18) > 0.8f);
        float rightInnerEdge = SampleMedian(overlap.Value, 28, -18);
        Assert.True(rightInnerEdge > 0.8f, $"Internal contour seam remained at x=28: {rightInnerEdge}.");
        Assert.True(SampleMedian(overlap.Value, 28, -25) > 0.8f);
        Assert.InRange(SampleMedian(overlap.Value, 45.5f, -10), 0.55f, 0.575f);
        Assert.InRange(SampleMedian(overlap.Value, 46.5f, -10), 0.425f, 0.45f);
    }

    [Fact]
    public void RejectsOversizedAndOverlyComplexOutlinesBeforeRasterWork()
    {
        TestFontFace face = new() { Shape = OutlineShape.Oversized };
        Assert.Null(DrawingMsdfGenerator.Generate(face, 9, DrawingFontVariations.Empty));

        face.Shape = OutlineShape.HighComplexity;
        Assert.Null(DrawingMsdfGenerator.Generate(face, 10, DrawingFontVariations.Empty));
    }

    [Fact]
    public void AppliesVariationCoordinatesAndReturnsNullForUnsupportedOutlines()
    {
        TestFontFace face = new();
        DrawingFontVariations variations = new([new DrawingFontVariation(0x77647468, 12)]);
        DrawingGlyphRaster? variable = DrawingMsdfGenerator.Generate(face, 1, variations);
        Assert.NotNull(variable);
        Assert.Equal(12, face.LastVariation);
        Assert.Equal(56, variable.Value.Info.Width);

        face.SupportsOutline = false;
        Assert.Null(DrawingMsdfGenerator.Generate(face, 1, DrawingFontVariations.Empty));
    }

    [Fact]
    public void RasterizationAllocationsAreBoundedAndShaderSupportsBothTargets()
    {
        TestFontFace face = new();
        _ = DrawingMsdfGenerator.Generate(face, 1, DrawingFontVariations.Empty);
        long before = GC.GetAllocatedBytesForCurrentThread();
        DrawingGlyphRaster? raster = DrawingMsdfGenerator.Generate(face, 1, DrawingFontVariations.Empty);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.NotNull(raster);
        Assert.True(allocated <= 256_000, $"Unexpected per-glyph allocation: {allocated} bytes.");

        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, ShaderLanguage.Hlsl, out GeneratedShaderArtifact? hlsl));
        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, ShaderLanguage.Wgsl, out GeneratedShaderArtifact? wgsl));
        Assert.Contains("1024", hlsl!.Source, StringComparison.Ordinal);
        Assert.Contains("ddx", hlsl.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dpdx", wgsl!.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("median", hlsl.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("median", wgsl.Source, StringComparison.OrdinalIgnoreCase);
    }

    private static float SampleMedian(DrawingGlyphRaster raster, float x, float y)
    {
        float red = SampleChannel(raster, x, y, 0);
        float green = SampleChannel(raster, x, y, 1);
        float blue = SampleChannel(raster, x, y, 2);
        return MathF.Max(MathF.Min(red, green), MathF.Min(MathF.Max(red, green), blue));
    }

    private static float SampleChannel(DrawingGlyphRaster raster, float x, float y, int channel)
    {
        float pixelX = x - raster.Info.Origin.X - 0.5f;
        float pixelY = y - raster.Info.Origin.Y - 0.5f;
        int x0 = Math.Clamp((int)MathF.Floor(pixelX), 0, raster.Info.Width - 1);
        int y0 = Math.Clamp((int)MathF.Floor(pixelY), 0, raster.Info.Height - 1);
        int x1 = Math.Min(x0 + 1, raster.Info.Width - 1);
        int y1 = Math.Min(y0 + 1, raster.Info.Height - 1);
        float tx = Math.Clamp(pixelX - MathF.Floor(pixelX), 0, 1);
        float ty = Math.Clamp(pixelY - MathF.Floor(pixelY), 0, 1);
        float Read(int sampleX, int sampleY) =>
            raster.Pixels.Span[sampleY * raster.Info.RowStrideBytes + sampleX * 4 + channel] / 255f;

        float top = float.Lerp(Read(x0, y0), Read(x1, y0), tx);
        float bottom = float.Lerp(Read(x0, y1), Read(x1, y1), tx);
        return float.Lerp(top, bottom, ty);
    }

    private enum OutlineShape
    {
        Rectangle,
        Curved,
        EvenOddHole,
        NonZeroSameWinding,
        NonZeroReversedHole,
        Concave,
        CurvedHole,
        OverlappingContours,
        Oversized,
        HighComplexity
    }

    private sealed class TestFontFace : IDrawingVariableFontFace
    {
        public OutlineShape Shape { get; set; }
        public bool SupportsOutline { get; set; } = true;
        public float LastVariation { get; private set; }
        public string FamilyName => "MSDF Test";
        public float UnitsPerEm => 1000;
        public float Ascent => 800;
        public float Descent => -200;
        public float LineGap => 200;

        public bool TryGetGlyphId(int codePoint, out uint glyphId)
        {
            glyphId = (uint)codePoint;
            return true;
        }

        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) =>
            GetGlyphMetrics(glyphId, fontSize, DrawingFontVariations.Empty);

        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize, DrawingFontVariations variations)
        {
            float width = 36 + (variations.Count == 0 ? 0 : variations.Coordinates[0].Value);
            return new DrawingGlyphMetrics(width + 12, new Vector2(0, -36), new DrawingRect(0, -36, width, 36));
        }

        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) =>
            TryGetGlyphOutline(glyphId, fontSize, DrawingFontVariations.Empty, builder);

        public bool TryGetGlyphOutline(
            uint glyphId,
            float fontSize,
            DrawingFontVariations variations,
            DrawingPathBuilder builder)
        {
            builder.Reset();
            if (!SupportsOutline)
            {
                return false;
            }

            LastVariation = variations.Count == 0 ? 0 : variations.Coordinates[0].Value;
            float right = 36 + LastVariation;
            switch (Shape)
            {
                case OutlineShape.Curved:
                    builder.MoveTo(new(0, -18)).CubicTo(new(0, -38), new(right, -38), new(right, -18))
                        .CubicTo(new(right, 2), new(0, 2), new(0, -18)).Close();
                    break;
                case OutlineShape.EvenOddHole:
                    builder.FillRule = DrawingFillRule.EvenOdd;
                    AddRect(builder, 0, -48, 48, 0);
                    AddRect(builder, 14, -34, 34, -14);
                    break;
                case OutlineShape.NonZeroSameWinding:
                    AddRect(builder, 0, -48, 48, 0);
                    AddRect(builder, 14, -34, 34, -14);
                    break;
                case OutlineShape.NonZeroReversedHole:
                    AddRect(builder, 0, -48, 48, 0);
                    builder.MoveTo(new(14, -34)).LineTo(new(14, -14)).LineTo(new(34, -14))
                        .LineTo(new(34, -34)).Close();
                    break;
                case OutlineShape.Concave:
                    builder.MoveTo(new(0, -36)).LineTo(new(36, -36)).LineTo(new(36, -24))
                        .LineTo(new(12, -24)).LineTo(new(12, 0)).LineTo(new(0, 0)).Close();
                    break;
                case OutlineShape.CurvedHole:
                    builder.FillRule = DrawingFillRule.EvenOdd;
                    builder.AddEllipse(new DrawingEllipse(new Vector2(24, -24), 22, 22));
                    builder.AddEllipse(new DrawingEllipse(new Vector2(24, -24), 10, 10));
                    break;
                case OutlineShape.OverlappingContours:
                    AddRect(builder, 0, -36, 28, 0);
                    AddRect(builder, 16, -24, 44, 12);
                    AddRect(builder, 28, -30, 46, 6);
                    break;
                case OutlineShape.Oversized:
                    AddRect(builder, -1_000_000, -1_000_000, 1_000_000, 1_000_000);
                    break;
                case OutlineShape.HighComplexity:
                    for (int i = 0; i < 600; i++)
                    {
                        AddRect(builder, 0, -36, 36, 0);
                    }
                    break;
                default:
                    AddRect(builder, 0, -36, right, 0);
                    break;
            }

            return true;
        }

        private static void AddRect(DrawingPathBuilder builder, float left, float top, float right, float bottom) =>
            builder.MoveTo(new(left, top)).LineTo(new(right, top)).LineTo(new(right, bottom))
                .LineTo(new(left, bottom)).Close();
    }
}
