using Aibou.Animation.Vector;
using StbImageSharp;

internal static class InkDrawings
{
    public static VectorDocument Trace(string[] files, string? fill = null)
    {
        var ink = new VectorLayer { Id = "ink" };
        var paint = new VectorLayer { Id = "paint" };
        int width = 0, height = 0;
        foreach (string file in files)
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
                VectorInkRegionMap.Detect(mask, width, height).CopyEnclosedMask(mask);
                AddDrawing(paint, fill);
            }

            void AddDrawing(VectorLayer layer, string color)
            {
                var path = VectorRasterTrace.TraceBoundaries(mask, width, height, simplificationTolerance: .25f);
                layer.Cels.Add(new VectorCel
                {
                    Id = $"{layer.Id}-{frame}", Frame = frame, Fill = color,
                    Path = path.Verbs.IsEmpty ? null : VectorSvgImporter.FormatPath(path)
                });
            }
        }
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
