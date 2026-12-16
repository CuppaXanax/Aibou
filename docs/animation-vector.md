# Aibou.Animation.Vector

`Aibou.Animation.Vector` composes `Aibou.Drawing` paths and shaped glyph runs into
validated, nested symbols. It depends only on `Aibou.Animation` and
`Aibou.Drawing`; it does not register a host loop or renderer.

## Golden path

The runnable `samples/Aibou.Samples.VectorAnimation` program imports
`GoldenPath.svg`, rasterizes its layered hills and sun with
`Aibou.Drawing.Software`, then writes a binary PPM image:

```powershell
dotnet run --project samples\Aibou.Samples.VectorAnimation
```

The sample uses only CPU rasterization and produces `golden-path.ppm` in the
current directory. Set SVG and output paths with the first and second arguments.
The integration test renders the same fixture and checks that camera parallax
changes the raster.

## Authoring

```csharp
using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;

VectorSymbol hero = new("hero", 128, 128, framesPerSecond: 24, frameCount: 48)
    .Add(new VectorPathElement(path, DrawingBrush.Solid(DrawingColor.CornflowerBlue),
        new VectorTransform2D(new Vector2(16, 8), 0, Vector2.One))
    {
        Name = "body",
        Bone = "torso",
        ParallaxDepth = 0.8f
    })
    .Animate(new VectorTransformTrack("body",
    [
        new VectorTransformKeyframe(0, VectorTransform2D.Identity),
        new VectorTransformKeyframe(1, new(new Vector2(12, 0), 0.1f, Vector2.One))
    ]))
    .OnFrame(12, context => Console.WriteLine($"Frame {context.Frame}"));

VectorMovie movie = new([hero]);
movie.Draw("hero", canvas, timeSeconds: 0.5f, cameraOffset: new Vector2(4, 0), rig: pose);
movie.DispatchScripts("hero", previousTime: 0.4f, currentTime: 0.6f);
```

Build symbols and validate them before publication. A `VectorMovie` rejects
duplicate symbol names, nested-symbol cycles, and transform tracks whose named
targets are absent; published symbol authoring lists cannot be changed. Transform
tracks interpolate position, scale, opacity and shortest-path rotation and clamp
outside their key range. Frame scripts are explicit C# delegates and are invoked
only by `DispatchScripts` on crossed frames in `(previousTime, currentTime]`.
Drawing and scrubbing never dispatch scripts.

`VectorRig` evaluates named parented 2D bones and offers a planar two-bone IK
angle solver. For warmed zero-allocation pose evaluation, create a pose once with
`CreatePose()` and reuse it with `Evaluate(pose)`. Element `Bone` names bind to
the corresponding evaluated pose.
Typography is renderer-neutral: shape text with `IDrawingTextShaper` and attach
the resulting `DrawingGlyphRun` as a `VectorTextElement`. Parallax depth is
multiplied by the supplied camera offset per element. Set `GlyphTracks` with
`VectorGlyphTransformTrack` entries to animate individual zero-based glyph
indices; the movie prepares immutable single-glyph runs once and samples their
transform tracks without allocating during playback.

## SVG import subset

`VectorSvgImporter.Import` reads root `width`/`height` and filled `<path>`
elements, including `id` and `data-parallax` attributes. Supported path commands
are absolute/relative `M`, `L`, `H`, `V`, `C`, `Q`, and `Z`; fills support
`#RGB`, `#RRGGBB`, black, white, red, green, blue, and `none`. Unsupported path
commands, elements, transforms, inline styles, colors, and malformed numbers
fail explicitly rather than being silently dropped. XML DTD and external entity
resolution are disabled. Hexadecimal and CSS named SVG colors are decoded from
sRGB into the linear-light `DrawingColor` space. `VectorLottieImporter.Import`
supports shape layers with one static Bézier path, one solid fill, static
scale/rotation/opacity, and keyframed position. It rejects unsupported
layer/shape types and animated paths or non-position transforms. Neither
importer implements full SVG/CSS, gradients,
masks, filters, images, or full Lottie compatibility.

Nested symbols can use a shared absolute child clock or synchronize their full
child duration to the parent duration, with optional speed and time offset.
Scripts dispatch on that derived child clock. Nested instances can clip children
with a rectangle and/or path. `VectorInteractiveStateMachine` provides named,
trigger-driven transitions between movie symbols. `VectorPathMorph` validates
matching path topology; its authoring-time `Sample` method creates an immutable
path and allocates. `VectorMovie` prepares immutable morph paths at each owning
symbol frame during construction, quantizes draw times by flooring to that
symbol's frame index. `TrimTrack` and `DashOffsetTrack` provide animated trim
ranges and dash phase; their trimmed paths and dash styles are prepared at the
same symbol-frame cadence. The aggregate path/stroke sample limit defaults to
16,384. Use the overload with `maxPreparedMorphSamples` to tune that limit; the
movie checks the required count before materializing any samples. A third
constructor argument, `maxPreparedGlyphRuns`, bounds split glyph runs and also
defaults to 16,384. `VectorPathTrim` offers authoring-time trim with optional
seam wrap; static stroke dash patterns remain available through
`DrawingStrokeStyle`.

## Integration boundary

The integration entry points are `VectorMovie.Draw`, `VectorMovie.DispatchScripts`,
`VectorSymbol`, `VectorPathElement`, `VectorTextElement`, `VectorSymbolInstance`,
`VectorTransformTrack`, `VectorGlyphTransformTrack`, `VectorPathTrimTrack`,
`VectorDashOffsetTrack`, `VectorRig`, and `VectorSvgImporter`. Host code owns the
canvas, clock, and user state; pass prepared time in seconds and call script
dispatch separately from rendering. No changes are made to solution registration,
layering smoke tests, benchmarks, host applications, or cinematic bridges.
