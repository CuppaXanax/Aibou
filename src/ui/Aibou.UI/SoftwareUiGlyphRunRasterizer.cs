using System.Numerics;
using Aibou.Drawing;

namespace Aibou.UI;

internal sealed class SoftwareUiGlyphRunRasterizer : IUiGlyphRunRasterizer
{
    private readonly Dictionary<GlyphKey, DrawingMesh2D?> _glyphMeshes = new(GlyphKeyComparer.Instance);

    public void DrawGlyphRun(
        Span<byte> rgba8,
        int surfaceWidth,
        int surfaceHeight,
        DrawingGlyphRun glyphRun,
        Vector2 origin,
        UiColor color,
        UiRect? clip = null)
    {
        foreach (DrawingPositionedGlyph glyph in glyphRun.Glyphs.Span)
        {
            if (glyph.GlyphId == 0)
            {
                continue;
            }

            var key = new GlyphKey(glyphRun.FontFace, glyph.GlyphId, glyphRun.FontSize);
            if (!_glyphMeshes.TryGetValue(key, out DrawingMesh2D? mesh))
            {
                var builder = new DrawingPathBuilder();
                mesh = glyphRun.FontFace.TryGetGlyphOutline(glyph.GlyphId, glyphRun.FontSize, builder)
                    ? DrawingPathTessellator.TessellateFill(builder.Build())
                    : null;
                _glyphMeshes.Add(key, mesh);
            }

            if (mesh is null)
            {
                continue;
            }

            ReadOnlySpan<Vector2> vertices = mesh.Vertices;
            ReadOnlySpan<int> indices = mesh.Indices;
            Vector2 glyphOrigin = origin + glyph.Position;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector2 first = vertices[indices[i]] + glyphOrigin;
                Vector2 second = vertices[indices[i + 1]] + glyphOrigin;
                Vector2 third = vertices[indices[i + 2]] + glyphOrigin;
                RasterizeTriangle(rgba8, surfaceWidth, surfaceHeight, first, second, third, color, clip);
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

        int x0 = Math.Clamp((int)MathF.Floor(MathF.Min(first.X, MathF.Min(second.X, third.X))), 0, width);
        int y0 = Math.Clamp((int)MathF.Floor(MathF.Min(first.Y, MathF.Min(second.Y, third.Y))), 0, height);
        int x1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(first.X, MathF.Max(second.X, third.X))), 0, width);
        int y1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(first.Y, MathF.Max(second.Y, third.Y))), 0, height);
        if (clip is UiRect clipping)
        {
            x0 = Math.Max(x0, (int)MathF.Floor(clipping.X));
            y0 = Math.Max(y0, (int)MathF.Floor(clipping.Y));
            x1 = Math.Min(x1, (int)MathF.Ceiling(clipping.Right));
            y1 = Math.Min(y1, (int)MathF.Ceiling(clipping.Bottom));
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

                int offset = ((y * width) + x) * 4;
                Blend(pixels, offset, color);
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 point) =>
        (point.X - a.X) * (b.Y - a.Y) - (point.Y - a.Y) * (b.X - a.X);

    private static void Blend(Span<byte> pixels, int offset, UiColor color)
    {
        if (color.A == byte.MaxValue)
        {
            pixels[offset] = color.R;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.B;
            pixels[offset + 3] = color.A;
            return;
        }

        int inverseAlpha = byte.MaxValue - color.A;
        pixels[offset] = (byte)((color.R * color.A + pixels[offset] * inverseAlpha) / byte.MaxValue);
        pixels[offset + 1] = (byte)((color.G * color.A + pixels[offset + 1] * inverseAlpha) / byte.MaxValue);
        pixels[offset + 2] = (byte)((color.B * color.A + pixels[offset + 2] * inverseAlpha) / byte.MaxValue);
        pixels[offset + 3] = (byte)(color.A + pixels[offset + 3] * inverseAlpha / byte.MaxValue);
    }

    private readonly record struct GlyphKey(IDrawingFontFace FontFace, uint GlyphId, float FontSize);

    private sealed class GlyphKeyComparer : IEqualityComparer<GlyphKey>
    {
        public static GlyphKeyComparer Instance { get; } = new();

        public bool Equals(GlyphKey x, GlyphKey y) =>
            ReferenceEquals(x.FontFace, y.FontFace) && x.GlyphId == y.GlyphId && x.FontSize.Equals(y.FontSize);

        public int GetHashCode(GlyphKey key) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.FontFace), key.GlyphId, key.FontSize);
    }
}
