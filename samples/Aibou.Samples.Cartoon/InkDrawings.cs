using Aibou.Animation.Vector;
using StbImageSharp;

internal static class InkDrawings
{
    public static VectorDocument Trace(string[] files)
    {
        var ink = new VectorLayer { Id = "ink" };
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
            var path = VectorRasterTrace.TraceBoundaries(mask, width, height, simplificationTolerance: .25f);
            int frame = ink.Cels.Count;
            ink.Cels.Add(new VectorCel
            {
                Id = $"ink-{frame}", Frame = frame,
                Path = path.Verbs.IsEmpty ? null : VectorSvgImporter.FormatPath(path)
            });
        }
        var paper = new VectorLayer
        {
            Id = "paper",
            Cels = [new() { Id = "white", Fill = "#ffffff", Path = $"M0 0H{width}V{height}H0Z" }]
        };
        return new VectorDocument
        {
            Width = width, Height = height,
            Symbols = [new() { Id = "drawing", Layers = [paper, ink] }],
            Shots = [new() { Id = "keys", Symbol = "drawing", Frames = ink.Cels.Count }]
        };
    }
}
