# Vector inbetweens

`Aibou.Animation.Vector` now includes managed authoring helpers for preparing vector contour inbetweens. The authored `DrawingPath` coordinates are top-left-origin pixel coordinates, matching `VectorSymbol` dimensions. `VectorInbetweenBuilder.Bake()` returns an ordinary `VectorSymbol`; pass it to the existing `VectorMovie` player. No separate animation runtime or SVG serializer is added.

## Runnable C# example

For the eight-frame eyelid study, run:

```powershell
dotnet run -c Release --project samples\Aibou.Samples.Cartoon -- eye-study eye.png
```

Read the sheet left to right, top to bottom. The brow anticipates the opening,
the opaque lid uncovers the iris, and the highlight has its own visibility
range. `EyeStudy.cs` measures the tapered lash tip on each outline separately:
the inner and outer edges do not have equal arc lengths. Inspect the corners
on the middle drawings as well as the closed and open poses.

From the repository root, create a small console project and reference the vector and software-drawing projects:

```powershell
dotnet new console -f net11.0 -n VectorInbetweenDemo
dotnet add .\VectorInbetweenDemo\VectorInbetweenDemo.csproj reference .\src\animation\Aibou.Animation.Vector\Aibou.Animation.Vector.csproj .\src\graphics\Aibou.Drawing.Software\Aibou.Drawing.Software.csproj
```

Replace `VectorInbetweenDemo\Program.cs` with this complete program, then run `dotnet run --project .\VectorInbetweenDemo\VectorInbetweenDemo.csproj`:

```csharp
using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;

const int fps = 12;
const int frameCount = 24;
DrawingBrush white = DrawingBrush.Solid(DrawingColor.White);
DrawingPath source = new DrawingPathBuilder()
    .MoveTo(new Vector2(20, 36))
    .CubicTo(new Vector2(22, 12), new Vector2(54, 12), new Vector2(58, 36))
    .LineTo(new Vector2(58, 54))
    .LineTo(new Vector2(20, 54))
    .Close()
    .Build();
DrawingPath target = new DrawingPathBuilder()
    .MoveTo(new Vector2(26, 34))
    .LineTo(new Vector2(70, 18))
    .CubicTo(new Vector2(94, 24), new Vector2(92, 48), new Vector2(70, 52))
    .LineTo(new Vector2(26, 54))
    .Close()
    .Build();

VectorInbetweenBuilder author = new VectorInbetweenBuilder("logo", 128, 72, fps, frameCount)
    .AddContour("body", source, target, white, startFrame: 0, endFrame: 23)
    .AddLandmark("body", "upper-corner", startFraction: .25f, endFraction: .40f)
    .SetVisibility("body", visibleFromFrame: 0, visibleUntilFrameExclusive: frameCount);

// A named partial interval can have its own timing and paint.
DrawingPath sourceStroke = DrawingPath.CreatePolyline([new(16, 62), new(112, 62)]);
DrawingPath targetStroke = DrawingPath.CreatePolyline([new(16, 64), new(112, 64)]);
author.AddPartialContour("underline", sourceStroke, targetStroke,
    startFromFraction: .15f, startToFraction: .85f,
    endFromFraction: .10f, endToFraction: .70f,
    fill: DrawingBrush.Solid(DrawingColor.Transparent), startFrame: 4, endFrame: 18,
    stroke: white, strokeStyle: new DrawingStrokeStyle(2));

// Split both endpoints at matching normalized distances to author independent segments.
DrawingPath[] sourceHalves = VectorContourSplitter.Split(sourceStroke, [.5f]);
DrawingPath[] targetHalves = VectorContourSplitter.Split(targetStroke, [.5f]);
author.AddContour("underline-left", sourceHalves[0], targetHalves[0],
    DrawingBrush.Solid(DrawingColor.Transparent), startFrame: 0, endFrame: 10, stroke: white);
author.AddContour("underline-right", sourceHalves[1], targetHalves[1],
    DrawingBrush.Solid(DrawingColor.Transparent), startFrame: 10, endFrame: 23, stroke: white);

// An opaque geometric reveal widens a matched contour; visibility only gates its frame range.
author.AddContour("reveal", DrawingPath.CreateRect(new DrawingRect(4, 28, 2, 12)),
    DrawingPath.CreateRect(new DrawingRect(4, 28, 76, 12)), DrawingBrush.Solid(DrawingColor.Green),
    startFrame: 0, endFrame: 23)
    .SetVisibility("reveal", visibleFromFrame: 4, visibleUntilFrameExclusive: 18);

// A topology change is an explicit crossfade between ordinary static paths.
author.AddTopologyTransition("spark", DrawingPath.CreateCircle(new Vector2(104, 20), 3),
    DrawingPath.CreateRect(new DrawingRect(100, 16, 8, 8)), white,
    DrawingBrush.Solid(DrawingColor.Red), startFrame: 8, durationFrames: 4);
author.AddEmergence("highlight", DrawingPath.CreateCircle(new Vector2(64, 10), 2),
    white, startFrame: 3, durationFrames: 5);
author.AddDisappearance("guide", DrawingPath.CreatePolyline([new(8, 68), new(120, 68)]),
    DrawingBrush.Solid(DrawingColor.Transparent), startFrame: 17, durationFrames: 5,
    stroke: white, strokeStyle: new DrawingStrokeStyle(1));

VectorSymbol symbol = author.Bake();
VectorMovie movie = new([symbol]);
using SoftwareDrawingDevice device = new();
using IDrawingTarget targetSurface = device.CreateTarget(128, 72);
using (IDrawingCanvas canvas = device.BeginDraw(targetSurface))
{
    canvas.Clear(DrawingColor.Transparent);
    movie.Draw(symbol.Name, canvas, timeSeconds: 12f / fps);
}
```

## Authoring behavior

- `AddContour(name, start, end, ...)` declares one named source/target contour correspondence. Compatible Bézier verb/point layouts retain their control points; incompatible layouts with matching fill rule and closure are resampled by normalized arc length and baked as a polyline morph.
- `AddLandmark(contour, landmark, startFraction, endFraction)` constrains correspondence by anchoring a named pair of normalized arc-length positions. Landmarks are sorted by source distance at bake time; target fractions must advance in the same direction. Intermediate samples are distributed between those anchors.
- `VectorContourSplitter.Split` and `AddPartialContour` create open arc segments so independently named pieces can use different tween intervals. Splitting fractions are normalized arc lengths; partial extraction does not wrap across the contour seam.
- `SetVisibility(name, firstFrame, endFrameExclusive)` sets a half-open frame range for a contour or topology-transition group. Boundary changes are baked into opacity keys with sub-frame steps, so authored frame samples are exact. When visibility and a fade overlap, the builder composes their opacity into one transform track.
- For an opaque geometric reveal, tween a narrow contour to a wider contour with `AddContour` and gate the result with `SetVisibility`; this morphs the geometry without a topology crossfade.
- `AddEmergence` and `AddDisappearance` fade static paths over a frame duration. `AddTopologyTransition` crossfades between source and destination paths when their topology cannot be morphed safely.
- `Bake()` only prepares authoring data. `VectorMovie` remains responsible for bounded frame-quantized path samples and playback.

## Limits

Each contour correspondence must contain exactly one non-zero-length contour at each endpoint, with matching fill rule and open/closed state. Different verb layouts are approximated by arc-length sampling (default 16 intervals per landmark span, maximum 256); landmarks align endpoint positions but are not world-space pin constraints. Use `AddTopologyTransition` for changes in closure, fill rule, or contour count; it crossfades the two paths and does not infer a split/merge correspondence. Partial segments are open paths and are most useful for strokes or independently closed fill regions. All paths remain caller-authored `DrawingPath` objects; path-to-SVG serialization is outside this API.
