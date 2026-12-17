# Vector paint authoring

`Aibou.Animation.Vector` provides managed authoring helpers for hand-drawn ink
and flat-color masks. The APIs use `Aibou.Drawing.DrawingPath` and
`DrawingColor`; they add no runtime package dependencies or rendering host.
Use `VectorRasterTrace.TraceBoundaries` on a copied region mask to recover
editable paths. The cartoon CLI combines both steps, filling all enclosed
regions on a separate `paint` layer below the original ink:

```powershell
dotnet run -c Release --project samples\Aibou.Samples.Cartoon -- trace painted.json --fill '#FFBA45' first.png last.png
```

The smooth trace uses `CopyUnderpaintMask` to extend the fill one pixel
under four-connected adjacent ink, avoiding paper fringes where two
antialiased edges meet. `--exact` keeps the unexpanded `CopyEnclosedMask`.
The CLI never silently bridges gaps. For broken lines, call `Repair` before
`Detect` and check the resulting labels before publishing.

## Runnable example

From the repository root, create a small console project and reference the
existing vector project:

```powershell
dotnet new console -n VectorPaintDemo
dotnet add .\VectorPaintDemo\VectorPaintDemo.csproj reference .\src\animation\Aibou.Animation.Vector\Aibou.Animation.Vector.csproj
```

Replace `VectorPaintDemo\Program.cs` with this complete program, then run
`dotnet run --project .\VectorPaintDemo`:

```csharp
using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;

const int width = 7;
const int height = 7;
byte[] ink = new byte[width * height];
for (int x = 1; x <= 5; x++)
{
    ink[width + x] = 255;
    ink[5 * width + x] = 255;
}
for (int y = 2; y <= 4; y++)
{
    ink[y * width + 1] = 255;
    ink[y * width + 5] = 255;
}
ink[width + 3] = 0; // A one-pixel break in the top edge.

byte[] repairedInk = new byte[ink.Length];
VectorInkGapRepair.Repair(ink, width, height, maximumGapPixels: 1, repairedInk);
VectorInkRegionMap regions = VectorInkRegionMap.Detect(repairedInk, width, height);
int[] paletteByRegion = regions.Regions
    .Select(region => region.IsEnclosed ? 0 : -1)
    .ToArray();
VectorPaletteFill fills = VectorPaletteFill.Create(
    regions, [DrawingColor.CornflowerBlue], paletteByRegion);
DrawingColor[] flatPixels = new DrawingColor[width * height];
fills.CopyPixels(flatPixels);

DrawingPath centerline = DrawingPath.CreatePolyline(
    [new Vector2(1, 4), new Vector2(3, 3), new Vector2(5, 4)]);
DrawingPath variableWidthOutline = VectorInkOutline.Create(
    centerline, [1.5f, 3f, 1.5f], lineCap: DrawingLineCap.Round);

Console.WriteLine($"Enclosed regions: {regions.Regions.Count(region => region.IsEnclosed)}");
Console.WriteLine($"Center fill: {flatPixels[3 * width + 3].ToRgba8Straight():X8}");
Console.WriteLine($"Outline bounds: {variableWidthOutline.Bounds}");
```

The example uses only an in-memory synthetic mask. It repairs the short break,
labels the background once, assigns a palette entry to enclosed regions, and
builds a fillable variable-width stroke outline.

## Shared mask and coordinate contract

All mask APIs take a tightly packed row-major `ReadOnlySpan<byte>` with exactly
`width * height` entries. Any nonzero value is ink; zero is background. Width
and height must be positive. Coordinates are top-left based, and integer pixel
`(x, y)` occupies the edge-aligned unit square `[x, x + 1] × [y, y + 1]`.
Destination spans must have exactly the same number of entries. Gap repair
supports in-place use; other APIs leave their input untouched.

`VectorInkRegionMap.Detect(mask, width, height)` labels four-connected background
components once. Label zero is ink; positive labels identify regions in stable
row-major discovery order. A region touching any image edge is exterior, and
`VectorInkRegion.Bounds` uses pixel edges. Reuse `Labels`, `GetLabelAt`,
`CopyRegionMask`, or `CopyEnclosedMask` for later operations; masks contain 255
for matching pixels and zero elsewhere. Diagonally touching background pixels
are distinct regions.

`VectorInkGapRepair.Repair` copies the input then bridges only bounded zero runs
of at most `maximumGapPixels` along horizontal, vertical, or diagonal scan lines.
A zero run must have ink at both ends on the same scan line, with each end
continuing by at least one more ink pixel in that scan direction. This avoids
bridging most isolated corners and junctions. The operation does not connect
arbitrary-angle gaps or infer stroke endpoints; choosing a larger limit can
close real features as well as line breaks. A limit of zero copies
without changing the mask.

`VectorPaletteFill.Create` consumes an existing region map. Supply one palette
index per positive region ID in ascending order; use `-1` for the exterior or
any region that should remain blank. Palette colors use `DrawingColor`'s
linear-light representation. `CopyPixels` writes one color per pixel and uses
the optional fallback color for ink and unassigned regions.

`VectorInkOutline.Create` flattens the centerline with `DrawingPathFlattener`
and returns a closed `DrawingPath` suitable for filling. The scalar-width
overload applies a constant full width. The variable-width overload needs one
positive finite full width for each flattened centerline sample, in contour
order; a closed contour's repeated seam point also needs a width matching its
first sample. `tolerance` controls curve flattening. `DrawingLineCap` selects
butt, round, or square endpoints; joins use a bounded miter (four radii). Outline
construction approximates round caps with line segments. It is an authoring-time
operation and allocates its flattened samples and output geometry.

Region labels and masks intentionally stop at raster analysis: callers can
continue using the shared labels for palette mapping or provide their own
vectorization/serialization. Gap repair is conservative and local, not a
substitute for manual cleanup of ambiguous line art.
