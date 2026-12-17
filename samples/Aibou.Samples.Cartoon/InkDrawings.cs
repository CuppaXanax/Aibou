using System.Numerics;
using Aibou.Animation.Vector;
using StbImageSharp;

internal static class InkDrawings
{
    public static VectorDocument Trace(string[] args)
    {
        string? fill = null;
        bool exact = false;
        int scale = 1, first = 0;
        while (first < args.Length && args[first].StartsWith("--", StringComparison.Ordinal))
        {
            switch (args[first++])
            {
                case "--fill" when first < args.Length:
                    fill = args[first++];
                    break;
                case "--exact":
                    exact = true;
                    break;
                case "--scale" when first < args.Length:
                    scale = int.Parse(args[first++]);
                    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
                    break;
                default:
                    throw new ArgumentException("Expected --exact, --scale N or --fill '#RRGGBB'.");
            }
        }
        if (first == args.Length)
        {
            throw new ArgumentException("Expected at least one source drawing.");
        }
        var ink = new VectorLayer { Id = "ink" };
        var paint = new VectorLayer { Id = "paint" };
        int width = 0, height = 0;
        foreach (string file in args.AsSpan(first))
        {
            using var input = File.OpenRead(file);
            var image = ImageResult.FromStream(input, ColorComponents.GreyAlpha);
            if (ink.Cels.Count == 0)
            {
                width = image.Width;
                height = image.Height;
            }
            else if (image.Width != width || image.Height != height)
            {
                throw new ArgumentException($"All drawings must be {width}x{height}: {file}");
            }

            // Threshold dark ink after compositing straight-alpha samples over white paper.
            byte[] mask = new byte[checked(width * height)];
            for (int i = 0; i < mask.Length; i++)
            {
                if ((255 - image.Data[i * 2]) * image.Data[i * 2 + 1] >= 128 * 255)
                {
                    mask[i] = 255;
                }
            }
            int frame = ink.Cels.Count;
            AddDrawing(ink, "#000000");
            if (fill is not null)
            {
                var regions = VectorInkRegionMap.Detect(mask, width, height);
                if (exact)
                {
                    regions.CopyEnclosedMask(mask);
                }
                else
                {
                    regions.CopyUnderpaintMask(mask);
                }
                AddDrawing(paint, fill);
            }

            void AddDrawing(VectorLayer layer, string color)
            {
                var path = exact
                    ? VectorRasterTrace.TraceBoundaries(mask, width, height, simplificationTolerance: .25f)
                    : VectorRasterTrace.TraceSmoothBoundaries(mask, width, height);
                if (scale != 1)
                {
                    path = path.Transform(Matrix3x2.CreateScale(scale));
                }
                layer.Cels.Add(new VectorCel
                {
                    Id = $"{layer.Id}-{frame}", Frame = frame, Fill = color,
                    Path = path.Verbs.IsEmpty ? null : VectorSvgImporter.FormatPath(path)
                });
            }
        }
        width = checked(width * scale);
        height = checked(height * scale);
        var paper = new VectorLayer
        {
            Id = "paper",
            Cels = [new() { Id = "white", Fill = "#ffffff", Path = $"M0 0H{width}V{height}H0Z" }]
        };
        return new VectorDocument
        {
            Width = width, Height = height,
            Symbols = [new() { Id = "drawing", Layers = fill is null ? [paper, ink] : [paper, paint, ink] }],
            Shots = [new() { Id = "keys", Symbol = "drawing", Frames = ink.Cels.Count }]
        };
    }
}
