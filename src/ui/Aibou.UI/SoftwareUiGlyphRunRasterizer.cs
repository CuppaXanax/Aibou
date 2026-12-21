using System.Numerics;
using Aibou.Drawing;

namespace Aibou.UI;

internal sealed class SoftwareUiGlyphRunRasterizer : IUiGlyphRunRasterizer, IDisposable
{
    private const int GlyphCacheCapacity = 512;
    private readonly DrawingGlyphCache _glyphCache = new(GlyphCacheCapacity);
    private readonly Func<DrawingMesh2D?> _meshFactory;
    private IDrawingFontFace? _meshFontFace;
    private DrawingFontVariations? _meshVariations;
    private float _meshFontSize;
    private uint _meshGlyphId;

    public SoftwareUiGlyphRunRasterizer() => _meshFactory = CreateMesh;

    public void DrawGlyphRun(
        Span<byte> rgba8,
        int surfaceWidth,
        int surfaceHeight,
        DrawingGlyphRun glyphRun,
        Vector2 origin,
        UiColor color,
        UiRect? clip = null)
    {
        ArgumentNullException.ThrowIfNull(glyphRun);
        ValidateSurface(rgba8, surfaceWidth, surfaceHeight);
        if (color.A == 0 || surfaceWidth == 0 || surfaceHeight == 0 ||
            clip is UiRect bounds && (bounds.IsEmpty || !float.IsFinite(bounds.X) ||
                !float.IsFinite(bounds.Y) || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Bottom)))
        {
            return;
        }

        foreach (DrawingPositionedGlyph glyph in glyphRun.Glyphs.Span)
        {
            if (glyph.GlyphId == 0 || glyph.Metrics.Bounds.IsEmpty)
            {
                continue;
            }

            Vector2 glyphOrigin = origin + glyph.Position;
            if (TryResolveRasterFace(glyphRun.FontFace, glyph.GlyphId,
                    out IDrawingFontFace face, out uint glyphId) &&
                face is IDrawingRasterFontFace rasterFace)
            {
                DrawingFontRasterCapabilities capabilities = rasterFace.RasterCapabilities;
                DrawingFontHintingMode hinting = (capabilities & DrawingFontRasterCapabilities.Hinting) != 0
                    ? DrawingFontHintingMode.Normal
                    : DrawingFontHintingMode.None;
                bool supportsColor = (capabilities & DrawingFontRasterCapabilities.PremultipliedColor) != 0;
                bool supportsCoverage = (capabilities & DrawingFontRasterCapabilities.GrayscaleCoverage) != 0;
                bool? isColorGlyph = face is IDrawingColorGlyphFontFace colorFace
                    ? colorFace.IsColorGlyph(glyphId)
                    : null;

                if (supportsColor && isColorGlyph != false)
                {
                    DrawingGlyphCacheVariant colorVariant = new(
                        hinting,
                        DrawingPixelFormat.Rgba8Unorm,
                        DrawingAlphaMode.Premultiplied,
                        Fraction(glyphOrigin),
                        glyphRun.Variations);
                    if (_glyphCache.TryGetOrRasterize(rasterFace, glyphId, glyphRun.FontSize,
                            colorVariant, out DrawingGlyphRaster colorRaster))
                    {
                        DrawRaster(rgba8, surfaceWidth, surfaceHeight, colorRaster, glyphOrigin,
                            color, intrinsicColor: true, clip);
                        continue;
                    }
                }

                if (supportsCoverage)
                {
                    DrawingGlyphCacheVariant coverageVariant = new(
                        hinting,
                        DrawingPixelFormat.A8Unorm,
                        DrawingAlphaMode.Premultiplied,
                        Fraction(glyphOrigin),
                        glyphRun.Variations);
                    if (_glyphCache.TryGetOrRasterize(rasterFace, glyphId, glyphRun.FontSize,
                            coverageVariant, out DrawingGlyphRaster coverageRaster))
                    {
                        DrawRaster(rgba8, surfaceWidth, surfaceHeight, coverageRaster, glyphOrigin,
                            color, intrinsicColor: false, clip);
                        continue;
                    }
                }
            }

            DrawingGlyphCacheVariant outlineVariant = new(
                DrawingFontHintingMode.None,
                DrawingPixelFormat.A8Unorm,
                DrawingAlphaMode.Premultiplied,
                variations: glyphRun.Variations);
            _meshFontFace = glyphRun.FontFace;
            _meshVariations = glyphRun.Variations;
            _meshFontSize = glyphRun.FontSize;
            _meshGlyphId = glyph.GlyphId;
            DrawingMesh2D? mesh;
            try
            {
                mesh = _glyphCache.GetOrCreateMesh(
                    glyphRun.FontFace,
                    glyph.GlyphId,
                    glyphRun.FontSize,
                    outlineVariant,
                    _meshFactory);
            }
            finally
            {
                _meshFontFace = null;
                _meshVariations = null;
                _meshFontSize = 0;
                _meshGlyphId = 0;
            }
            if (mesh is null)
            {
                continue;
            }

            ReadOnlySpan<Vector2> vertices = mesh.Vertices;
            ReadOnlySpan<int> indices = mesh.Indices;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector2 first = vertices[indices[i]] + glyphOrigin;
                Vector2 second = vertices[indices[i + 1]] + glyphOrigin;
                Vector2 third = vertices[indices[i + 2]] + glyphOrigin;
                RasterizeTriangle(rgba8, surfaceWidth, surfaceHeight, first, second, third, color, clip);
            }
        }
    }

    public void Dispose() => _glyphCache.Dispose();

    private DrawingMesh2D? CreateMesh()
    {
        IDrawingFontFace fontFace = _meshFontFace!;
        DrawingFontVariations variations = _meshVariations!;
        DrawingPathBuilder builder = new();
        bool hasOutline = fontFace is IDrawingVariableFontFace variable
            ? variable.TryGetGlyphOutline(_meshGlyphId, _meshFontSize, variations, builder)
            : fontFace.TryGetGlyphOutline(_meshGlyphId, _meshFontSize, builder);
        return hasOutline ? DrawingPathTessellator.TessellateFill(builder.Build()) : null;
    }

    private static bool TryResolveRasterFace(
        IDrawingFontFace fontFace,
        uint glyphId,
        out IDrawingFontFace face,
        out uint localGlyphId)
    {
        if (fontFace is DrawingFontFallbackChain chain)
        {
            if (chain.TryResolveGlyph(glyphId, out IDrawingFontFace? resolved, out localGlyphId))
            {
                face = resolved;
                return true;
            }

            face = null!;
            return false;
        }

        face = fontFace;
        localGlyphId = glyphId;
        return true;
    }

    private static Vector2 Fraction(Vector2 value) =>
        new(value.X - MathF.Floor(value.X), value.Y - MathF.Floor(value.Y));

    private static void DrawRaster(
        Span<byte> pixels,
        int width,
        int height,
        DrawingGlyphRaster raster,
        Vector2 glyphOrigin,
        UiColor color,
        bool intrinsicColor,
        UiRect? clip)
    {
        DrawingGlyphRasterInfo info = raster.Info;
        if (info.Width == 0 || info.Height == 0)
        {
            return;
        }

        ReadOnlySpan<byte> source = raster.Pixels.Span;
        int channels = info.PixelFormat == DrawingPixelFormat.A8Unorm ? 1 : 4;
        if (info.RowStrideBytes < checked(info.Width * channels) ||
            info.RequiredByteLength > source.Length)
        {
            throw new InvalidDataException("A glyph raster has invalid dimensions or row stride.");
        }

        int left = SafeFloor(glyphOrigin.X + info.Origin.X);
        int top = SafeFloor(glyphOrigin.Y + info.Origin.Y);
        int x0 = Math.Max(0, left);
        int y0 = Math.Max(0, top);
        int x1 = Math.Min(width, SaturatingAdd(left, info.Width));
        int y1 = Math.Min(height, SaturatingAdd(top, info.Height));
        if (clip is UiRect clipBounds)
        {
            x0 = Math.Max(x0, ClampFloor(clipBounds.X, width));
            y0 = Math.Max(y0, ClampFloor(clipBounds.Y, height));
            x1 = Math.Min(x1, ClampCeiling(clipBounds.Right, width));
            y1 = Math.Min(y1, ClampCeiling(clipBounds.Bottom, height));
        }

        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        int surfaceStride = checked(width * 4);
        for (int y = y0; y < y1; y++)
        {
            int sourceRow = (y - top) * info.RowStrideBytes;
            int destinationRow = y * surfaceStride;
            for (int x = x0; x < x1; x++)
            {
                if (clip is UiRect sampleBounds &&
                    (x + 0.5f < sampleBounds.X || x + 0.5f >= sampleBounds.Right ||
                     y + 0.5f < sampleBounds.Y || y + 0.5f >= sampleBounds.Bottom))
                {
                    continue;
                }

                int sourceOffset = sourceRow + (x - left) * channels;
                int destinationOffset = destinationRow + x * 4;
                if (channels == 1)
                {
                    int coverageAlpha = source[sourceOffset] * color.A / byte.MaxValue;
                    BlendStraight(pixels, destinationOffset, color.R, color.G, color.B, coverageAlpha);
                    continue;
                }

                byte red;
                byte green = source[sourceOffset + 1];
                byte blue;
                if (info.PixelFormat == DrawingPixelFormat.Bgra8Unorm)
                {
                    blue = source[sourceOffset];
                    red = source[sourceOffset + 2];
                }
                else
                {
                    red = source[sourceOffset];
                    blue = source[sourceOffset + 2];
                }

                int rasterAlpha = source[sourceOffset + 3] * color.A / byte.MaxValue;
                if (info.AlphaMode == DrawingAlphaMode.Premultiplied)
                {
                    int sourceAlpha = source[sourceOffset + 3];
                    if (sourceAlpha == 0)
                    {
                        continue;
                    }

                    red = (byte)Math.Min(byte.MaxValue, (red * byte.MaxValue + sourceAlpha / 2) / sourceAlpha);
                    green = (byte)Math.Min(byte.MaxValue, (green * byte.MaxValue + sourceAlpha / 2) / sourceAlpha);
                    blue = (byte)Math.Min(byte.MaxValue, (blue * byte.MaxValue + sourceAlpha / 2) / sourceAlpha);
                }

                if (!intrinsicColor || channels == 1)
                {
                    red = color.R;
                    green = color.G;
                    blue = color.B;
                }

                BlendStraight(pixels, destinationOffset, red, green, blue, rasterAlpha);
            }
        }
    }

    private static void RasterizeTriangle(
        Span<byte> pixels,
        int width,
        int height,
        Vector2 first,
        Vector2 second,
        Vector2 third,
        UiColor color,
        UiRect? clip)
    {
        float area = Edge(first, second, third);
        if (MathF.Abs(area) < 0.0001f)
        {
            return;
        }

        int x0 = Math.Max(0, ClampFloor(MathF.Min(first.X, MathF.Min(second.X, third.X)), width));
        int y0 = Math.Max(0, ClampFloor(MathF.Min(first.Y, MathF.Min(second.Y, third.Y)), height));
        int x1 = Math.Min(width, ClampCeiling(MathF.Max(first.X, MathF.Max(second.X, third.X)), width));
        int y1 = Math.Min(height, ClampCeiling(MathF.Max(first.Y, MathF.Max(second.Y, third.Y)), height));
        if (clip is UiRect clipping)
        {
            x0 = Math.Max(x0, ClampFloor(clipping.X, width));
            y0 = Math.Max(y0, ClampFloor(clipping.Y, height));
            x1 = Math.Min(x1, ClampCeiling(clipping.Right, width));
            y1 = Math.Min(y1, ClampCeiling(clipping.Bottom, height));
        }

        for (int y = y0; y < y1; y++)
        {
            float py = y + 0.5f;
            for (int x = x0; x < x1; x++)
            {
                float px = x + 0.5f;
                Vector2 point = new(px, py);
                float e0 = Edge(first, second, point);
                float e1 = Edge(second, third, point);
                float e2 = Edge(third, first, point);
                bool inside = area > 0
                    ? e0 >= 0 && e1 >= 0 && e2 >= 0
                    : e0 <= 0 && e1 <= 0 && e2 <= 0;
                if (!inside || clip is UiRect bounds &&
                    (px < bounds.X || px >= bounds.Right || py < bounds.Y || py >= bounds.Bottom))
                {
                    continue;
                }

                BlendStraight(pixels, ((y * width) + x) * 4, color.R, color.G, color.B, color.A);
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 point) =>
        (point.X - a.X) * (b.Y - a.Y) - (point.Y - a.Y) * (b.X - a.X);

    private static void BlendStraight(Span<byte> pixels, int offset, byte red, byte green, byte blue, int sourceAlpha)
    {
        if (sourceAlpha <= 0)
        {
            return;
        }

        if (sourceAlpha >= byte.MaxValue)
        {
            pixels[offset] = red;
            pixels[offset + 1] = green;
            pixels[offset + 2] = blue;
            pixels[offset + 3] = byte.MaxValue;
            return;
        }

        int destinationAlpha = pixels[offset + 3];
        int inverseAlpha = byte.MaxValue - sourceAlpha;
        int outputAlpha = sourceAlpha + (destinationAlpha * inverseAlpha + 127) / byte.MaxValue;
        if (outputAlpha == 0)
        {
            return;
        }

        pixels[offset] = BlendChannel(red, pixels[offset], destinationAlpha, inverseAlpha, outputAlpha);
        pixels[offset + 1] = BlendChannel(green, pixels[offset + 1], destinationAlpha, inverseAlpha, outputAlpha);
        pixels[offset + 2] = BlendChannel(blue, pixels[offset + 2], destinationAlpha, inverseAlpha, outputAlpha);
        pixels[offset + 3] = (byte)outputAlpha;
    }

    private static byte BlendChannel(byte source, byte destination, int destinationAlpha, int inverseAlpha, int outputAlpha)
    {
        int sourceAlpha = byte.MaxValue - inverseAlpha;
        long premultiplied = (long)source * sourceAlpha * byte.MaxValue +
            (long)destination * destinationAlpha * inverseAlpha;
        int denominator = outputAlpha * byte.MaxValue;
        return (byte)Math.Clamp((premultiplied + denominator / 2) / denominator, 0, byte.MaxValue);
    }

    private static void ValidateSurface(Span<byte> pixels, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        long required = (long)width * height * 4;
        if (required > pixels.Length)
        {
            throw new ArgumentException("The pixel buffer is smaller than the requested surface dimensions.", nameof(pixels));
        }
    }

    private static int SafeFloor(float value) =>
        !float.IsFinite(value) || value <= int.MinValue ? int.MinValue :
        value >= int.MaxValue ? int.MaxValue : (int)MathF.Floor(value);

    private static int SaturatingAdd(int left, int right) =>
        left > int.MaxValue - right ? int.MaxValue : left + right;

    private static int ClampFloor(float value, int maximum) =>
        !float.IsFinite(value) || value <= 0 ? 0 :
        value >= maximum ? maximum : (int)MathF.Floor(value);

    private static int ClampCeiling(float value, int maximum) =>
        !float.IsFinite(value) || value <= 0 ? 0 :
        value >= maximum ? maximum : (int)MathF.Ceiling(value);
}
