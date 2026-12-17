# Raster pencil cels

The [Updraft sample](../samples/Aibou.Samples.Pencil/Program.cs) is a standalone
2D drawing, not a traced model. Only the sample needs `Aibou.Cinematics.Movie`
to write PNGs. The drawing, replay, file format and reducer all live in
`Aibou.Drawing.Software`. No device, font, model or editor is needed.

```powershell
dotnet run -c Release --project samples\Aibou.Samples.Pencil -- artifacts\pencil
```

Inspect `construction.png` for the head tilt, line of action and release arc.
Compare `before.png` and `after.png`: the gaze lifts toward the glider and the
mouth opens. The eraser and new marks are on the face layer only. `graphite.png`
hides the blue layer. In `brushes.png`, read from top to bottom:

* Four light-to-heavy pressure ramps with increasing diameter and paper tooth.
* Three gestural sweeps with increasing displacement and faint searching lines.
* Blue, graphite, crosshatched and dense crosshatched swatches.

`updraft.pcl` stores the approved sheet including the original marks underneath
the erasure. The sample reopens it and checks a later reuse against the first
exposure, failing on a delivery-pixel mismatch.

## Draw and revise

```csharp
using Aibou.Core.Time;
using Aibou.Drawing;
using Aibou.Drawing.Software;

PencilBrush lead = new(DrawingColor.Black, Width: 6, Search: 4);
PencilStroke mark = new(1, lead,
    [new(new(20, 60), .2f), new(new(88, 32)), new(new(144, 48), .6f)]);
PencilLayer ink = new(10, [mark]);
PencilCel key = new(7, [ink]);
PencilSheet sheet = new(160, 90, new FrameRate(24), [key], [new(0, 8, 7)]);
using SoftwareDrawingImage frame = new(sheet.Width, sheet.Height);
using SoftwareDrawingImage scratch = new(sheet.Width, sheet.Height);
sheet.Render(4, frame, scratch, DrawingColor.White);

PencilStroke lift = new(2, lead with { Width = 24, Grain = 0, Erase = true },
    [new(new(88, 32))]);
PencilLayer revised = ink with { Strokes = ink.Strokes.Add(lift) };
PencilCel replacement = key with { Layers = key.Layers.SetItem(0, revised) };
PencilSheet next = new(sheet.Width, sheet.Height, sheet.Rate, [replacement], sheet.Exposures);
```

`PencilBrush.Draw(image, points, seed)` also accepts a borrowed span directly
for live submission. Coordinates start at the upper left, with pixel centers
at half integers. Use pressure and linear straight color channels in [0,1].
The brush walks distance rather than pen event count; width and deposit vary
with pressure, and the taper is capped on short lines. A stationary stroke is
a dab at the final pressure. Grain modulates pigment with fixed paper tooth
and per-stroke noise. Jitter moves the centerline; search is a separate lighter,
longer-wave pass. Erasure reduces premultiplied RGB and alpha together.
Coordinates are limited to ±1,000,000 pixels, cumulative length per stroke
to 1,000,000 pixels and diameter to (0, 4096]. The same length check runs
before either brush pass and when preparing or loading a sheet.
`PencilStroke.Hatch` makes up to 100,000 editable
marks between two rails; reverse one or both rails to change the fan direction.

Construct a new sheet before replacing the published one. Layers composite
bottom to top, each into isolated scratch, so a lift reveals earlier layers.
Use immutable `SetItem`, `RemoveAt` and `with` to replace, remove, reorder or
hide content. Keep cel, layer and stroke IDs stable for unchanged texture.
An edit to a shared ID affects all its holds. Give a one-off redraw a new
cel ID and split its exposure; that also seeds a fresh texture. Ranges are
sorted, nonoverlapping, half-open frame indices at `Rate`. `At` returns null
in gaps; `Render` rejects them without modifying the target. Drawings are
screen-locked, not attached to geometry.

`Save` and `Load` borrow streams. Preview format `PCL1` stores little-endian
dimensions, rational rate, nested drawings/layers/strokes, full float recipes
and samples, then exposure references. Loading checks IDs, ranges and sample
validity, and budgets one million aggregate items by default. A larger trusted
production can pass a larger `itemLimit`. This is not a stable interchange
format or an untrusted-input work/time quota.

## Raster budget and checks

Supply two separate linear premultiplied RGBA8 images (8 bytes per raster
pixel combined, plus any stride padding). Use a transparent background for
compositing. Scale all spatial brush parameters and points together when
supersampling. `SoftwareLanczos` precomputes normalized, clipped Lanczos-3
taps with support widened independently by each reduction ratio. Both passes
operate on linear premultiplied floats, including when converting straight
sRGB at the boundaries. Scratch costs `16 * outputWidth * inputHeight` bytes
plus tap tables. Reuse one plan per concurrent operation. No upscaling.

Editing, preparation, serialization and PNG writing allocate. Warm stroke
submission, replay and prepared reduction do not. Replay targets identical
inputs on one runtime and architecture, not cross-platform float identity.
There is no GPU brush, automatic inbetweening, onion-skin UI or 3D capture.

```powershell
dotnet test tests\Aibou.UnitTests -c Release --filter "FullyQualifiedName~PencilTests|FullyQualifiedName~DrawingSoftwareTests"
dotnet test tests\Aibou.IntegrationTests -c Release --filter FullyQualifiedName~PencilReplayTests
dotnet publish samples\Aibou.Samples.Pencil -c Release -r win-arm64 -p:PublishAot=true -o artifacts\pencil-aot
.\artifacts\pencil-aot\Aibou.Samples.Pencil.exe artifacts\native-proof
```

Use `win-x64` for x64 Windows, as in the framework CI smoke test.
