# Vector frame inspection

`Aibou.Animation.Vector.Preview` provides offline diagnostics for comparing a candidate vector render with a reference. It uses the managed `SoftwareDrawingDevice`, `VectorPreviewRenderer`, and `VectorDocumentPlayer`; it does not add a renderer or alter playback. All coordinates are top-left-origin pixel coordinates.

`VectorInspectionImage` is an immutable copy of tightly packed RGBA8 bytes in row-major order (`RowStrideBytes == Width * 4`) with straight alpha. Construct images with exactly `width * height * 4` bytes. `RenderFrameRgba8` adapts the software drawing target's premultiplied pixels to that representation.

## Runnable example

To compare a black ink layer with a same-size dark-on-white or transparent
PNG, list the available layer addresses and pass one verbatim:

```powershell
$sample = 'samples\Aibou.Samples.Cartoon'
dotnet run -c Release --project $sample -- trace keys.json first.png last.png
dotnet run -c Release --project $sample -- layers keys.json keys
dotnet run -c Release --project $sample -- compare-ink keys.json keys 0 drawing/ink first.png proof
```

`compare-ink` converts the reference to grayscale darkness multiplied by
opacity. The selected layer must contain black ink on transparency, not a
white background. Inspect `layer.png`, `overlay.png` and `heatmap.png` in
the output directory. The printed intersection-over-union and differing
pixel count compare coverage at a threshold of 128. These are alignment
diagnostics, not an artistic score: smoothing pixel steps intentionally
changes some edge pixels.

This example builds a small synthetic document, renders it with the player, and produces comparison and motion diagnostics. Replace the synthetic `reference` with an approved reference render in your own tooling.

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;

VectorDocument document = new()
{
    Width = 64,
    Height = 48,
    Shots = [new VectorShot { Id = "shot", Symbol = "scene", Frames = 3 }],
    Symbols =
    [
        new VectorArtwork
        {
            Id = "scene",
            Layers =
            [
                new VectorLayer
                {
                    Id = "body",
                    Cels =
                    [
                        new VectorCel
                        {
                            Id = "body-cel",
                            Path = "M12 10 H42 V38 H12 Z",
                            Fill = "#4B90D8"
                        }
                    ]
                },
                new VectorLayer
                {
                    Id = "detail",
                    Cels =
                    [
                        new VectorCel
                        {
                            Id = "detail-cel",
                            Path = "M20 17 H28 V23 H20 Z",
                            Fill = "#F5D76E"
                        }
                    ]
                }
            ]
        }
    ]
};

VectorDocumentPlayer player = new(document);
VectorInspectionImage candidate = VectorPreviewRenderer.RenderFrameRgba8(
    document.Width, document.Height, 1,
    (canvas, frame) => player.Draw(canvas, "shot", frame));

// Use a second render as a stand-in reference; real callers can load an RGBA8 reference.
VectorInspectionImage reference = VectorPreviewRenderer.RenderFrameRgba8(
    document.Width, document.Height, 0,
    (canvas, frame) => player.Draw(canvas, "shot", frame));

VectorInspectionImage overlay = VectorAgentInspection.CreateReferenceOverlay(reference, candidate);
VectorInspectionImage heatmap = VectorAgentInspection.CreateDifferenceHeatmap(reference, candidate);
VectorSilhouetteComparison silhouette =
    VectorAgentInspection.CompareSilhouettes(reference, candidate);
VectorInspectionImage closeup =
    VectorAgentInspection.MagnifyCrop(heatmap, 8, 8, 40, 32, scale: 4);

IReadOnlyList<string> layerAddresses = player.GetLayerAddresses("shot");
VectorInspectionImage isolatedBody = VectorPreviewRenderer.RenderFrameRgba8(
    document.Width, document.Height, 1,
    (canvas, frame) => player.DrawLayer(canvas, "shot", frame, layerAddresses[0]));

DrawingPath path = VectorSvgImporter.ParsePath("M12 10 C18 2 34 2 42 10 L42 38 Z");
VectorInspectionImage pathAnnotated = VectorAgentInspection.AnnotatePath(candidate, path);
VectorInspectionImage landmarkAnnotated = VectorAgentInspection.AnnotateLandmarks(candidate,
[
    new VectorInspectionLandmark("center", new Vector2(27, 24),
        incomingControlPoint: new Vector2(20, 16),
        outgoingControlPoint: new Vector2(34, 16))
]);

IReadOnlyList<VectorChangedFrame> changedFrames = VectorAgentInspection.RenderChangedFrames(
    document.Width, document.Height, [0, 1, 2],
    (canvas, frame) => player.Draw(canvas, "shot", frame));
using (FileStream sheet = File.Create("agent-frames.png"))
{
    VectorPreviewRenderer.WriteContactSheetPng(sheet,
        changedFrames.Select(frame => frame.Frame).ToArray(),
        (canvas, frame) => player.Draw(canvas, "shot", frame));
}

VectorImageSequenceDiagnostics renderedMotion = VectorAgentInspection.AnalyzeRenderedSequence(
    [0, 1, 2],
    frame => VectorPreviewRenderer.RenderFrameRgba8(document.Width, document.Height, frame,
        (canvas, sampledFrame) => player.Draw(canvas, "shot", sampledFrame)));
VectorPathSequenceDiagnostics pathMotion =
    VectorAgentInspection.AnalyzePathSequence([path, path, path], firstFrame: 0);

Console.WriteLine($"Silhouette IoU: {silhouette.IntersectionOverUnion:F3}");
Console.WriteLine($"Changed frames: {string.Join(", ", changedFrames.Select(frame => frame.Frame))}");
Console.WriteLine($"Rendered centroid jitter: {renderedMotion.MaximumTemporalJitter:F3}px");
Console.WriteLine($"Path topology changes: {pathMotion.TopologyChangeCount}");
```

`overlay`, `heatmap`, `closeup`, `isolatedBody`, `pathAnnotated`, and `landmarkAnnotated` are RGBA8 images ready for an existing image encoder or inspection host. For PNG output through the existing preview exporter, call `VectorPreviewRenderer.WriteContactSheetPng` with the changed frame numbers and a callback to `player.Draw`.

## Diagnostics and limits

- `CreateReferenceOverlay` composites each straight-alpha RGBA8 input over white paper, then maps the resulting ink coverage to reference-red and candidate-cyan. Opaque black is full ink, opaque white and transparent pixels are paper, and transparent antialiased black edges retain fractional alpha. Aligned ink combines to white; displaced ink is visible as red/cyan. `CreateDifferenceHeatmap` compares all four RGBA channels.
- `MeasureSilhouette` and `CompareSilhouettes` use the alpha channel and a configurable byte threshold. They report area, coverage, centroid, bounds, four-neighbor perimeter, intersection-over-union, and symmetric difference.
- `MagnifyCrop` uses nearest-neighbor sampling and requires an in-bounds integer crop.
- `GetPathPoints` returns encoded point indices and identifies anchors versus Bézier controls. `AnnotatePath` draws the path, handles, and point indices; `AnnotateLandmarks` draws labels and optional incoming/outgoing handles.
- `GetLayerAddresses` returns root and nested artwork/layer addresses; `DrawLayer` renders one addressed layer and its nested subtree. Address components escape `/` as `\/` and `\` as `\\`, so IDs containing separators remain distinct. Isolated drawing is an inspection operation and rebuilds a filtered frame view; use ordinary `Draw` for warmed playback.
- The basic `RenderChangedFrames` overload renders every requested frame and retains pixel changes within that sequence. Its dirty-frame overload accepts a caller-selected subset and never invokes the draw callback for unselected frames; it trusts that selection and does not compare the current document with a prior edit. Change counts compare selected renders in frame order.
- `AnalyzeRenderedSequence` measures alpha silhouettes, pixel change, centroid movement, and second-difference centroid jitter. `AnalyzePathSequence` flattens `DrawingPath` contours and compares them by index and arc-length samples, reporting topology/contour-count changes and second-difference point jitter. Samples must be in frame order; jitter is sensitive to uneven frame spacing. These diagnostics do not infer semantic correspondence between reordered contours or compensate for camera motion.
- Heatmaps, overlays, crops, and annotations are CPU-side inspection outputs. Large images and long frame sequences allocate copies; render only the frames and regions required by the review.

Tests use synthetic paths and documents only.
