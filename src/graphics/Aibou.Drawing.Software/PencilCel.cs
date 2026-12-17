using System.Collections.Immutable;

namespace Aibou.Drawing.Software;

/// <summary>Screen-locked raster drawing in bottom-to-top layer order.
/// Use record copies and immutable array edits to retain previous revisions.</summary>
public sealed record PencilCel(int Id, ImmutableArray<PencilLayer> Layers)
{
    internal void Validate()
    {
        if (Layers.IsDefault)
        {
            throw new ArgumentException("Missing layers.");
        }

        HashSet<int> layers = [];
        HashSet<int> marks = [];
        foreach (PencilLayer layer in Layers)
        {
            if (layer is null || !layers.Add(layer.Id) || layer.Strokes.IsDefault || layer.Opacity is not (>= 0 and <= 1))
            {
                throw new ArgumentException("Invalid or duplicate layer.");
            }

            marks.Clear();
            foreach (PencilStroke mark in layer.Strokes)
            {
                if (mark is null || !marks.Add(mark.Id))
                {
                    throw new ArgumentException("Missing or duplicate stroke.");
                }

                mark.Brush.Validate(mark.Points.AsSpan());
            }
        }
    }

    internal void Render(SoftwareDrawingImage target, SoftwareDrawingImage scratch, DrawingColor background)
    {
        for (int y = 0; y < target.Height; y++)
        {
            Span<byte> row = target.Buffer.Span[(y * target.RowStrideBytes)..];
            for (int x = 0; x < target.Width; x++)
            {
                SoftwarePixelCodec.Write(background, row[(x * 4)..], target.PixelFormat, target.AlphaMode);
            }
        }

        foreach (PencilLayer layer in Layers)
        {
            if (!layer.Visible || layer.Opacity == 0)
            {
                continue;
            }

            for (int y = 0; y < target.Height; y++)
            {
                scratch.Buffer.Span.Slice(y * scratch.RowStrideBytes, target.Width * 4).Clear();
            }

            uint seed = PencilBrush.Mix(PencilBrush.Mix((uint)Id) ^ (uint)layer.Id);
            foreach (PencilStroke stroke in layer.Strokes)
            {
                stroke.Brush.Draw(scratch, stroke.Points.AsSpan(), (int)PencilBrush.Mix(seed ^ (uint)stroke.Id));
            }

            for (int y = 0; y < target.Height; y++)
            {
                Span<byte> row = target.Buffer.Span[(y * target.RowStrideBytes)..];
                ReadOnlySpan<byte> source = scratch.Buffer.Span[(y * scratch.RowStrideBytes)..];
                for (int i = 0; i < target.Width * 4; i += 4)
                {
                    if (source[i + 3] != 0)
                    {
                        DrawingColor color = SoftwarePixelCodec.Read(source[i..], scratch.PixelFormat, scratch.AlphaMode);
                        PencilBrush.Blend(row[i..], color, color.A * layer.Opacity, false);
                    }
                }
            }
        }
    }
}
