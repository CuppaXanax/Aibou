using Aibou.Animation.Vector;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VectorAgentInspectionIntegrationTests
{
    [Fact]
    public void PlayerLayersRenderAsIsolatedSyntheticRgba8Previews()
    {
        VectorDocument document = new()
        {
            Width = 8,
            Height = 4,
            Shots = [new VectorShot { Id = "shot", Symbol = "scene", Frames = 2 }],
            Symbols =
            [
                new VectorArtwork
                {
                    Id = "scene",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "red",
                            Cels = [new VectorCel { Id = "red-cel", Path = "M0 0H3V3H0Z", Fill = "#FF0000" }]
                        },
                        new VectorLayer
                        {
                            Id = "blue",
                            Cels = [new VectorCel { Id = "blue-cel", Path = "M5 1H8V4H5Z", Fill = "#0000FF" }]
                        },
                        new VectorLayer
                        {
                            Id = "nested",
                            Cels = [new VectorCel { Id = "face-instance", Symbol = "face" }]
                        }
                    ]
                },
                new VectorArtwork
                {
                    Id = "face",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "eye",
                            Cels = [new VectorCel { Id = "eye-cel", Path = "M3 3H4V4H3Z", Fill = "#00FF00" }]
                        }
                    ]
                }
            ]
        };
        VectorDocumentPlayer player = new(document);
        IReadOnlyList<string> layers = player.GetLayerAddresses("shot");
        VectorInspectionImage full = VectorPreviewRenderer.RenderFrameRgba8(
            8, 4, 0, (canvas, frame) => player.Draw(canvas, "shot", frame));
        VectorInspectionImage isolatedRed = VectorPreviewRenderer.RenderFrameRgba8(
            8, 4, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, layers[0]));
        VectorInspectionImage isolatedBlue = VectorPreviewRenderer.RenderFrameRgba8(
            8, 4, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, layers[1]));
        VectorInspectionImage isolatedNested = VectorPreviewRenderer.RenderFrameRgba8(
            8, 4, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, layers[3]));

        Assert.Equal(["scene/red", "scene/blue", "scene/nested", "scene/nested/face/eye"], layers);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(full, 1, 1, 8));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(full, 6, 2, 8));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(full, 3, 3, 8));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(isolatedRed, 1, 1, 8));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(isolatedRed, 6, 2, 8));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(isolatedBlue, 1, 1, 8));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(isolatedBlue, 6, 2, 8));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(isolatedNested, 3, 3, 8));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(isolatedNested, 1, 1, 8));
    }

    private static byte[] Pixel(VectorInspectionImage image, int x, int y, int width) =>
        image.Pixels.Span.Slice((y * width + x) * 4, 4).ToArray();
}
