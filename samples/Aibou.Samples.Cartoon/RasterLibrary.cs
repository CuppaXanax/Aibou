using Aibou.Drawing;
using Aibou.Drawing.Software;
using StbImageSharp;

internal sealed class RasterLibrary(string directory) : IDisposable
{
    private readonly Dictionary<string, SoftwareDrawingImage> _images = new(StringComparer.Ordinal);

    public IDrawingImage Resolve(string id)
    {
        if (!_images.TryGetValue(id, out var image))
        {
            using var stream = File.OpenRead(Path.Combine(directory, id));
            var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            image = new SoftwareDrawingImage(decoded.Data, decoded.Width, decoded.Height, checked(decoded.Width * 4),
                DrawingPixelFormat.Rgba8UnormSrgb, DrawingAlphaMode.Straight);
            _images.Add(id, image);
        }
        return image;
    }

    public void Dispose()
    {
        foreach (var image in _images.Values)
        {
            image.Dispose();
        }
        _images.Clear();
    }
}
