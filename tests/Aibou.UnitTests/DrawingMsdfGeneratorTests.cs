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

        ReadOnlySpan<byte> pixels = raster.Pixels.Span;
        int center = (22 * raster.Info.RowStrideBytes) + 22 * 4;
        Assert.True(pixels[center] > 240);
        Assert.True(pixels[center + 1] > 240);
        Assert.True(pixels[center + 2] > 240);
        Assert.Equal(255, pixels[center + 3]);
        bool hasMultipleChannels = false;
        for (int index = 0; index < pixels.Length / 4; index++)
        {
            int offset = index * 4;
            hasMultipleChannels |= pixels[offset] != pixels[offset + 1] || pixels[offset + 1] != pixels[offset + 2];
        }
        Assert.True(hasMultipleChannels);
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
        Assert.True(Sample(evenOddHole.Value, 24, -24) < 128);
        Assert.True(Sample(evenOddHole.Value, 4, -24) > 128);

        face.Shape = OutlineShape.NonZeroSameWinding;
        DrawingGlyphRaster? sameWinding = DrawingMsdfGenerator.Generate(face, 4, DrawingFontVariations.Empty);
        Assert.NotNull(sameWinding);
        Assert.True(Sample(sameWinding.Value, 24, -24) > 128);

        face.Shape = OutlineShape.NonZeroReversedHole;
        DrawingGlyphRaster? nonZeroHole = DrawingMsdfGenerator.Generate(face, 5, DrawingFontVariations.Empty);
        Assert.NotNull(nonZeroHole);
        Assert.True(Sample(nonZeroHole.Value, 24, -24) < 128);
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
        Assert.InRange(allocated, 1, 256_000);

        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, ShaderLanguage.Hlsl, out GeneratedShaderArtifact? hlsl));
        Assert.True(DrawingShaders.TryGetArtifact(DrawingShaders.Fill, ShaderLanguage.Wgsl, out GeneratedShaderArtifact? wgsl));
        Assert.Contains("1024", hlsl!.Source, StringComparison.Ordinal);
        Assert.Contains("ddx", hlsl.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dpdx", wgsl!.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("median", hlsl.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("median", wgsl.Source, StringComparison.OrdinalIgnoreCase);
    }

    private static byte Sample(DrawingGlyphRaster raster, float x, float y)
    {
        int pixelX = (int)MathF.Floor(x - raster.Info.Origin.X);
        int pixelY = (int)MathF.Floor(y - raster.Info.Origin.Y);
        return raster.Pixels.Span[pixelY * raster.Info.RowStrideBytes + pixelX * 4];
    }

    private enum OutlineShape
    {
        Rectangle,
        Curved,
        EvenOddHole,
        NonZeroSameWinding,
        NonZeroReversedHole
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
