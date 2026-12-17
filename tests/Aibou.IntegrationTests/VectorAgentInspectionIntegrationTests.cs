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

    [Fact]
    public void LayerAddressesEscapeSeparatorsAndIsolateCollidingUnescapedPaths()
    {
        VectorDocument document = new()
        {
            Width = 3,
            Height = 1,
            Shots = [new VectorShot { Id = "shot", Symbol = "scene", Frames = 1 }],
            Symbols =
            [
                new VectorArtwork
                {
                    Id = "scene",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "host/child",
                            Cels = [new VectorCel { Id = "first-instance", Symbol = "leaf" }]
                        },
                        new VectorLayer
                        {
                            Id = "host",
                            Cels = [new VectorCel { Id = "second-instance", Symbol = "child/leaf" }]
                        },
                        new VectorLayer
                        {
                            Id = @"back\slash",
                            Cels = [new VectorCel { Id = "backslash-cel", Path = "M2 0H3V1H2Z", Fill = "#00FF00" }]
                        }
                    ]
                },
                new VectorArtwork
                {
                    Id = "leaf",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "shape",
                            Cels = [new VectorCel { Id = "first-shape", Path = "M0 0H1V1H0Z", Fill = "#FF0000" }]
                        }
                    ]
                },
                new VectorArtwork
                {
                    Id = "child/leaf",
                    Layers =
                    [
                        new VectorLayer
                        {
                            Id = "shape",
                            Cels = [new VectorCel { Id = "second-shape", Path = "M1 0H2V1H1Z", Fill = "#0000FF" }]
                        }
                    ]
                }
            ]
        };
        VectorDocumentPlayer player = new(document);
        IReadOnlyList<string> addresses = player.GetLayerAddresses("shot");
        VectorInspectionImage first = VectorPreviewRenderer.RenderFrameRgba8(
            3, 1, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, addresses[1]));
        VectorInspectionImage second = VectorPreviewRenderer.RenderFrameRgba8(
            3, 1, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, addresses[3]));
        VectorInspectionImage backslash = VectorPreviewRenderer.RenderFrameRgba8(
            3, 1, 0, (canvas, frame) => player.DrawLayer(canvas, "shot", frame, addresses[4]));

        Assert.Equal(
            [
                @"scene/host\/child",
                @"scene/host\/child/leaf/shape",
                @"scene/host",
                @"scene/host/child\/leaf/shape",
                @"scene/back\\slash"
            ],
            addresses);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(first, 0, 0, 3));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(first, 1, 0, 3));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(second, 1, 0, 3));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(second, 0, 0, 3));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(backslash, 2, 0, 3));
    }

    private static byte[] Pixel(VectorInspectionImage image, int x, int y, int width) =>
        image.Pixels.Span.Slice((y * width + x) * 4, 4).ToArray();
}
