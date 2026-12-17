# Raster-to-vector authoring

`Aibou.Animation.Vector.VectorRasterTrace` converts a tightly packed, row-major `ReadOnlySpan<byte>` ink mask into editable `Aibou.Drawing.DrawingPath` geometry. A nonzero byte is ink. The mask length must equal `width * height`; coordinates use the top-left origin and pixel edges, with pixel `(x, y)` occupying `[x, x + 1] × [y, y + 1]`.

The APIs are managed and use the existing Drawing path types. No image, tracing, or serialization package is required.

## Example

To trace one or more same-size dark ink drawings on white or transparent
paper into a standalone editable exposure sheet:

```powershell
$sample = 'samples\Aibou.Samples.Cartoon'
dotnet run -c Release --project $sample -- trace keys.json first.png last.png
dotnet run -c Release --project $sample -- sheet keys.json keys keys.png 0 1
dotnet run -c Release --project $sample -- trace proof.json --scale 6 --fill '#FFBA45' first.png
dotnet run -c Release --project $sample -- still proof.json keys proof.png 0
```

`trace` replaces the destination document after validation. It thresholds
grayscale over white at 128, smooths closed boundaries and fits editable
cubic curves. It creates one black `ink` cel per input in order (including
blanks) over a removable white `paper` layer. This extracts silhouettes,
not colors, semantic layers or automated inbetweens. The source images
are not needed for playback.

`--exact` keeps raster edges instead, useful for pixel art, narrow details
and sharp corners. `--scale N` scales the traced geometry before rasterization.
Use `still` for a full-resolution frame, not an enlarged thumbnail. For visual
review compare the same crop in exact and smooth modes, then check the
painted version for seams, lost holes and changes in stroke width.

This complete console-program body builds a synthetic ring, traces its boundary and centerline, then places the smoothed silhouette in a vector movie. Put it in a .NET console project that references `Aibou.Animation.Vector`.

```csharp
using System;
using Aibou.Animation.Vector;
using Aibou.Drawing;

const int width = 9;
const int height = 9;
byte[] mask = new byte[width * height];

for (int y = 1; y < 8; y++)
{
    for (int x = 1; x < 8; x++)
    {
        if (x < 3 || x > 5 || y < 3 || y > 5)
        {
            mask[y * width + x] = byte.MaxValue;
        }
    }
}

byte[] cleaned = VectorRasterTrace.CleanupMask(
    mask, width, height, minimumComponentPixels: 1, maximumHolePixels: 0);
DrawingPath boundary = VectorRasterTrace.TraceBoundaries(cleaned, width, height);
DrawingPath simplified = VectorRasterTrace.Simplify(boundary, tolerance: 0.15f);
DrawingPath silhouette = VectorRasterTrace.FitCubics(simplified, maximumError: 0.35f);
DrawingPath[] centerlines = VectorRasterTrace.TraceCenterlines(cleaned, width, height);

VectorSymbol symbol = new VectorSymbol("raster", width, height)
    .Add(new VectorPathElement(
        silhouette,
        DrawingBrush.Solid(new DrawingColor(1, 1, 1)),
        VectorTransform2D.Identity));
VectorMovie movie = new([symbol]);

Console.WriteLine($"Boundary contours: {silhouette.Contours.Length}");
Console.WriteLine($"Centerline paths: {centerlines.Length}");
```

## Operations

- `CleanupMask` returns a new normalized mask (`0` or `255`). It removes 4-connected ink components smaller than `minimumComponentPixels` and fills enclosed 4-connected background holes up to `maximumHolePixels`. Set the hole threshold to zero to leave holes alone. The input is not modified.
- `TraceBoundaries` returns one path with one closed contour per raster boundary. Its `EvenOdd` fill rule preserves nested holes and disconnected components. At diagonal pixel contacts it follows right turns, keeping 4-connected ink islands as separate contours. An optional positive simplification tolerance reduces contour points.
- `TraceSmoothBoundaries` applies two cyclic triangular filters to the pixel edges to suppress stair steps while compensating for curvature shrinkage, then fits cubic segments. It can soften corners or alter very narrow gaps; it does not infer ideal primitives.
- `TraceCenterlines` applies deterministic Zhang-Suen thinning and returns an array of centerline paths. Points are at pixel centers; branches are split into paths sharing their junction endpoints. Skeleton adjacency is 8-connected. Single-pixel components are represented by one-point paths.
- `Simplify` applies Ramer-Douglas-Peucker simplification independently to flattened contours. A tolerance of zero returns the original path.
- `FitCubics` recursively fits cubic Bézier segments to flattened contours. `maximumError` is a pixel-space sample-fit tolerance; use a larger value for fewer, smoother segments.

All tolerances are finite and nonnegative. Width and height must be positive, and the input span must have exactly `width * height` bytes. Boundary paths are in pixel-edge coordinates; centerline paths are in pixel-center coordinates. Callers can author vector elements directly from the returned paths. SVG/path serialization is intentionally outside this API.

## Limitations

This is binary-mask tracing, not grayscale thresholding or image preprocessing. Cleanup handles only small connected components and enclosed holes; it does not perform morphological closing, opening, or curve-aware repair. Boundary geometry follows the pixel-cell union exactly before optional simplification, so raw contours can be large. Centerlines are a thinning-based approximation rather than a medial-axis distance transform; diagonal connectivity and branch placement can differ from artistic intent. Cubic fitting operates on flattened samples and does not guarantee a globally optimal fit or remove self-intersections. The APIs return Drawing paths, not separate semantic regions or SVG output.
