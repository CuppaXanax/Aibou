using Aibou.Plugin.FreeType.Native;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class FreeTypeNativeBindingTests
{
    [Fact]
    public void MemoryFaceCopiesAndPinsFontDataWhileReadingMetricsAndOutlines()
    {
        byte[] fontBytes = DrawingTypographyTests.CreateMinimalFont();
        using FreeTypeNativeLibrary library = new();
        using FreeTypeNativeFace face = library.OpenMemoryFace(fontBytes);
        Array.Clear(fontBytes);

        FreeTypeNativeAbi.FaceInfo info = face.GetInfo();
        Assert.Equal(1, info.FaceCount);
        Assert.Equal(3, info.GlyphCount);
        Assert.Equal(1000, info.UnitsPerEm);
        Assert.Equal(800, info.Ascender);
        Assert.Equal(-200, info.Descender);
        Assert.Equal("Test Sans", face.GetFamilyName());

        uint glyphIndex = face.GetGlyphIndex('A');
        Assert.Equal(1u, glyphIndex);
        FreeTypeNativeAbi.GlyphData unscaled = face.LoadGlyph(
            glyphIndex, FreeTypeNativeAbi.LoadNoScale | FreeTypeNativeAbi.LoadNoBitmap);
        Assert.Equal(500, unscaled.Metrics.Width);
        Assert.Equal(700, unscaled.Metrics.Height);
        Assert.Equal(0, unscaled.Metrics.HorizontalBearingX);
        Assert.Equal(700, unscaled.Metrics.HorizontalBearingY);
        Assert.Equal(600, unscaled.Metrics.HorizontalAdvance);

        face.SetPixelSize(0, 20);
        FreeTypeNativeAbi.GlyphData outline = face.LoadGlyph(
            glyphIndex, FreeTypeNativeAbi.LoadNoBitmap | FreeTypeNativeAbi.LoadDefault);
        Assert.True(outline.OutlinePointCount > 0);
        Assert.True(outline.Metrics.HorizontalAdvance > 0);
        _ = FreeTypeNativeAbi.ReadOutlinePoint(outline, 0);
        _ = FreeTypeNativeAbi.ReadOutlineTag(outline, 0);
        _ = FreeTypeNativeAbi.ReadOutlineContourEnd(outline, 0);

        FreeTypeNativeAbi.GlyphData bitmap = face.LoadGlyph(glyphIndex, renderNormal: true);
        Assert.Equal(FreeTypeNativeAbi.PixelModeGray, bitmap.PixelMode);
        Assert.True(bitmap.BitmapWidth > 0);
        Assert.True(bitmap.BitmapRows > 0);
        Assert.NotEqual(IntPtr.Zero, bitmap.BitmapBuffer);
    }

    [Fact]
    public void MemoryFaceValidatesInputAndReportsNativeFontErrors()
    {
        using FreeTypeNativeLibrary library = new();
        byte[] empty = [];
        Assert.Throws<ArgumentException>(() => library.OpenMemoryFace(empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => library.OpenMemoryFace([1, 2, 3], -1));
        Assert.Throws<FreeTypeNativeException>(() => library.OpenMemoryFace([1, 2, 3]));
        Assert.Throws<FreeTypeNativeException>(() =>
            library.OpenMemoryFace(DrawingTypographyTests.CreateMinimalFont(), faceIndex: 1));
    }

    [Fact]
    public void FaceKeepsLibraryAliveAndDisposalIsIdempotent()
    {
        FreeTypeNativeLibrary library = new();
        FreeTypeNativeFace face = library.OpenMemoryFace(DrawingTypographyTests.CreateMinimalFont());
        library.Dispose();

        Assert.Equal(1u, face.GetGlyphIndex('A'));
        Assert.Null(face.GetVariation());
        face.Dispose();
        face.Dispose();
        Assert.Throws<ObjectDisposedException>(() => face.GetGlyphIndex('A'));
        library.Dispose();
    }

    [Fact]
    public void NonVariableFacesReportNoVariationMetadataAndNativeMappingAllocatesNothing()
    {
        using FreeTypeNativeLibrary library = new();
        using FreeTypeNativeFace face = library.OpenMemoryFace(DrawingTypographyTests.CreateMinimalFont());
        Assert.Null(face.GetVariation());
        Assert.Equal(1u, face.GetGlyphIndex('A'));
        face.SetPixelSize(0, 20);

        for (int i = 0; i < 32; i++)
        {
            _ = face.GetGlyphIndex('A');
            _ = face.LoadGlyph(1, renderNormal: true);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2048; i++)
        {
            _ = face.GetGlyphIndex('A');
            _ = face.LoadGlyph(1, renderNormal: true);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void PackageCarriesExpectedWindowsAndLinuxNativeAssets()
    {
        string runtimeAssets = Path.Combine(AppContext.BaseDirectory, "runtimes");
        Assert.True(File.Exists(Path.Combine(runtimeAssets, "win-x64", "native", "freetype.dll")));
        Assert.True(File.Exists(Path.Combine(runtimeAssets, "win-arm64", "native", "freetype.dll")));
        Assert.True(File.Exists(Path.Combine(runtimeAssets, "linux-x64", "native", "libfreetype.so")));
    }
}
