using Aibou.Animation.Vector;
using Aibou.Cinematics.Movie;
using StbImageSharp;

internal static class InkComparison
{
    public static void Write(VectorDocumentPlayer player, string shot, int frame, string layer,
        string referenceFile, string output, int width, int height)
    {
        using var input = File.OpenRead(referenceFile);
        var source = ImageResult.FromStream(input, ColorComponents.GreyAlpha);
        if (source.Width != width || source.Height != height)
        {
            throw new ArgumentException($"Expected a {width}x{height} reference. Compare at the same resolution.");
        }

        // Convert dark marks on white or transparent paper to black ink coverage.
        byte[] mask = new byte[checked(width * height * 4)];
        for (int i = 0; i < source.Data.Length; i += 2)
        {
            mask[i * 2 + 3] = (byte)(((255 - source.Data[i]) * source.Data[i + 1] + 127) / 255);
        }
        var reference = new VectorInspectionImage(width, height, mask);
        var candidate = VectorPreviewRenderer.RenderFrameRgba8(width, height, frame,
            (canvas, index) => player.DrawLayer(canvas, shot, index, layer));
        var comparison = VectorAgentInspection.CompareSilhouettes(reference, candidate, alphaThreshold: 128);
        Directory.CreateDirectory(output);
        Save("layer.png", candidate);
        Save("overlay.png", VectorAgentInspection.CreateReferenceOverlay(reference, candidate));
        Save("heatmap.png", VectorAgentInspection.CreateDifferenceHeatmap(reference, candidate));
        Console.WriteLine($"Ink IoU: {comparison.IntersectionOverUnion:F4}; differing pixels: {comparison.SymmetricDifferencePixels}");

        void Save(string name, VectorInspectionImage image)
        {
            var pixels = image.Pixels.Span;
            float[] rgba = new float[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                rgba[i] = pixels[i] / 255f;
            }
            using var png = File.Create(Path.Combine(output, name));
            MovieImageWriter.WritePng(png, rgba, image.Width, image.Height);
        }
    }
}
