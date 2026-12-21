using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Fonts;
using Aibou.Plugin.FreeType;
using Aibou.Plugin.HarfBuzz;
using Aibou.Surfaces;
using Aibou.UI;

namespace Aibou.Benchmarks;

public static class TypographyBenchmarkRunner
{
    private const int SurfaceWidth = 640;
    private const int SurfaceHeight = 96;
    private const int WarmupIterations = 500;
    private const int MeasuredIterations = 10_000;

    public static void Run()
    {
        byte[]? fontData = LoadFontData();
        if (fontData is null)
        {
            throw new FileNotFoundException("The typography benchmark requires an installed TrueType/OpenType font.");
        }

        using FreeTypeFontFace face = new(fontData);
        using HarfBuzzDrawingTextShaper shaper = new();
        DrawingTextStyle style = new(face, 24, DrawingColor.White);
        DrawingGlyphRun content = shaper.Shape("Aibou typography", style);
        DrawingGlyphRun whitespace = shaper.Shape("   ", style);
        UiPanel root = new() { Width = SurfaceWidth, Height = SurfaceHeight };
        using UiSurfaceHost host = new(new SurfaceId(9927), "TypographyBenchmark", SurfaceWidth, SurfaceHeight, root);
        byte[] pixels = new byte[SurfaceWidth * SurfaceHeight * 4];

        void DrawRetainedRuns()
        {
            host.GlyphRunRasterizer.DrawGlyphRun(pixels, SurfaceWidth, SurfaceHeight, content,
                new Vector2(8, 36), UiColor.White);
            host.GlyphRunRasterizer.DrawGlyphRun(pixels, SurfaceWidth, SurfaceHeight, whitespace,
                new Vector2(8, 68), UiColor.White);
        }

        for (int i = 0; i < WarmupIterations; i++)
        {
            DrawRetainedRuns();
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < MeasuredIterations; i++)
        {
            DrawRetainedRuns();
        }

        double elapsedSeconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double drawsPerSecond = MeasuredIterations / elapsedSeconds;
        Console.WriteLine($"Typography UI raster benchmark (.NET {Environment.Version})");
        Console.WriteLine($"Font: {face.FamilyName}");
        Console.WriteLine($"Scenario: retained hinted glyph raster, intrinsic-color-capable UI path, content + spaces");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Measured: {MeasuredIterations:N0} iterations in {elapsedSeconds:F3} s ({drawsPerSecond:N0} iterations/s); allocations: {allocated:N0} B."));
    }

    private static byte[]? LoadFontData()
    {
        string? configuredPath = Environment.GetEnvironmentVariable("AIBOU_TEST_FONT_PATH");
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return File.ReadAllBytes(configuredPath);
        }

        DrawingSystemFont? systemFont = DrawingSystemFontCatalog.Discover().FirstOrDefault();
        if (systemFont is null)
        {
            return null;
        }

        using TrueTypeFontFace face = systemFont.OpenFace();
        return face.OpenTypeData.ToArray();
    }
}
