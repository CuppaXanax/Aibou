# Aibou.Animation.Vector

`Aibou.Animation.Vector` composes `Aibou.Drawing` paths and shaped glyph runs into
validated, nested symbols. It depends only on `Aibou.Animation` and
`Aibou.Drawing`; it does not register a host loop or renderer.

For exposure sheets, nested facial animation, editing and shot-level rendering,
see [the Last Call cartoon workflow](cartoon.md).

For a drawing-to-animation workflow, start with [tracing ink](vector-trace.md)
and [painting regions](vector-paint.md). Use [landmark inbetweens](vector-inbetween.md)
for artist-directed motion and [frame inspection](vector-inspection.md) to
isolate layers, compare reference drawings and review changed frames.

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

## Vector document editing and publication

`VectorDocumentEditor` is the renderer-independent API for inspecting and changing
serialized `VectorDocument` drafts. `GetCelAtFrame` and `GetPoseAtFrame` return
the latest key at or before a zero-based frame; `FindCelById` and
`FindPoseById` address stable key IDs directly. `SetCel` / `SetPose` add or
replace a key by ID and keep its track frame-ordered; `RemoveCel` / `RemovePose`
remove by ID. Call `VectorDocumentEditor.Validate(document)` before consuming a
draft. Validation rejects malformed IDs and values, invalid key timing, missing
symbol references, duplicate identities, invalid paths/paint, and nested-symbol
cycles. It validates serialized authoring data only; it does not render.

`VectorDocumentStore.Publish(path, document)` validates and serializes before
staging a sibling file, flushes it, then replaces the destination and atomically
switches the store's live `Current` snapshot. Failed validation or disk staging
leaves the previous published snapshot and destination intact. Each
`VectorDocumentSnapshot` exposes a revision, copied JSON bytes, and a fresh
editable `Document` copy; callers cannot mutate the store's live state through a
returned model. This API performs no rendering and adds no command-line tool.

## SVG import subset

Use `VectorSvgImporter.ImportCover(svg, width, height)` to center and
uniformly scale the SVG to cover a raster target. Coordinates are transformed
before paths are flattened, so subdivision follows the target resolution.
The target clips excess artwork; parallax camera offsets are in target
pixels. `Import` retains the original artwork dimensions.

For an editable exposure, set `VectorCel.Path` to
`VectorSvgImporter.FormatPath(drawingPath)`. This writes absolute commands
and round-trippable coordinates, including quadratic and cubic controls.
The string carries geometry only: set paint on the cel, use opposite winding
for holes (nonzero fill), and use a blank cel rather than an empty path.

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
`VectorDashOffsetTrack`, `VectorRig`, `VectorSvgImporter`, and
`VectorDocumentPlayer`. Host code owns the
canvas, clock, and user state. `VectorMovie` takes seconds; the document
player takes integer shot frames. Dispatch scripts separately from drawing.
See [shot export](vector-movie-export.md) for the optional desktop movie adapter.

## Frame previews and dialogue inspection

The optional `Aibou.Animation.Vector.Preview` project provides
`VectorPreviewRenderer.WriteOnionSkinPng` and `WriteContactSheetPng`, using the
managed `Aibou.Drawing.Software` backend and the shared
`Aibou.Cinematics.Movie.MovieImageWriter` PNG encoder to write PNG data to a
caller-owned stream. Add a reference to that project to use the renderer
without adding either dependency to the base vector animation assembly. Supply an
`Action<IDrawingCanvas, int>` callback that draws the requested zero-based frame;
this keeps player, clock, and frame selection ownership in the calling
application. Onion-skin options control earlier/later exposure counts, frame
spacing, tint, opacity, and background. Contact-sheet options control the grid,
cell size, spacing, and background.

`VectorDialogueWaveform.Inspect` accepts RIFF/WAVE PCM16 mono audio at exactly
48 kHz and a requested bucket count. It returns the duration, decoded sample
count, and per-bucket minimum, maximum, and RMS amplitudes for waveform display.
The helper does not load files, play audio, or invoke a command-line or video
encoder.

```csharp
VectorPreviewRenderer.WriteOnionSkinPng(
    output, frame: 12, width: 640, height: 360,
    (canvas, frameIndex) => player.Draw(canvas, "opening", frameIndex),
    new VectorOnionSkinOptions { PreviousFrames = 3, NextFrames = 2, Opacity = 0.2f });

VectorDialogueWaveform waveform = VectorDialogueWaveform.Inspect(wavBytes, bucketCount: 640);
```

## Prepared document playback

`VectorDocumentPlayer` turns an editable `VectorDocument` into a defensive,
immutable playback snapshot:

```csharp
VectorDocumentPlayer player = new(document, imageId => imageAssets[imageId]);
player.Draw(canvas, shotId: "opening", frame: 24);
```

Preparation validates the document, parses vector cels, resolves borrowed
raster images once, and precomputes cel shape/paint tweens. It compiles each
shot frame into the existing `VectorMovie`/`VectorSymbol` renderer and uses
`AnimationTimeline` for sampled pose curves. Nested transforms are composed
before drawing each leaf. Drawing uses the requested zero-based shot frame and
draws nested artwork on that same frame clock. Layer poses support holds,
visibility, pivots, opacity, step sampling, rotation modes, cubic motion
controls, and cubic easing. Tweens support matching path topology, point
correspondence, normalized matching contour outlines, solid/linear-gradient
paint, and strokes. Mutating the source document after construction does not
change playback. The canvas and images returned by the resolver remain
caller-owned; preparation is bounded to 16,384 tween frames, one million
generated geometry points, and 16,384 compiled frame symbols to cap construction
memory. Shot frames outside their declared duration are rejected. Shot
audio/dialogue and cel viseme labels remain metadata; the player renders visuals
only.
