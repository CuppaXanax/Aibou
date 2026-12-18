# ADR-0023: Game UI, drawing surfaces and embedded editor views

## Status

Proposed. Allow an optional native Avalonia tool host as an amendment to
[ADR-0011](ADR-0011-wasm-webgpu-and-vscode-editor.md)'s “no standalone shell”
direction. Do not replace the VS Code strategy or require a desktop editor.

## Context

An inventory has tabs, text, controller focus and a rotating item preview.
Only the preview needs to render another view of a scene. Repainting and
uploading the entire inventory at the preview's frame rate wastes work.
A desktop material editor has the opposite problem: the desktop application
already owns the window and wants to host just the view.

## Decision

**Let the outer application own the window and dispatcher.** In a game,
compose a lightweight native HUD and, where supported, an optional retained
Avalonia menu. In a desktop tool, use normal Avalonia controls around an
embedded Aibou viewport. Do not initialize a competing headless application
or send the whole editor through a software game surface.

The layout supplies bounds, scale, clip, stacking and focus. Aibou supplies
the model, camera, lighting and texture. Composite the live view in order
with controls above and below it. Negotiate GPU sharing before promising
direct presentation. Avoid a readback and re-upload per frame. When sharing
is unavailable, offer an explicit bounded fallback or decline the view.
Follow [ADR-0017](ADR-0017-editor-hosting-and-play-isolation.md) for document,
session and view ownership, including embedded and separate native players.

* Route pointer enter, leave, capture, release and cancellation across bounds.
  Deliver keyboard, text and IME, touch, stylus and gamepad focus navigation
  to the focused owner. Preserve accessible roles, labels and explicit
  neighbors for irregular controls. Removing a surface cancels its capture.
* Run layout, control changes and reactive bindings on the owning dispatcher.
  Publish completed pixels or textures at a frame boundary. Redraw invalidated
  regions, including actual animation, not every registered window on every
  tick. Retire replaced textures only after the last reader and GPU fence.
* Respect the existing [alpha mode](../../src/ui/Aibou.Surfaces/SurfaceAlphaMode.cs).
  Prefer premultiplied composition. Convert straight inputs, channel order
  and color space explicitly at the boundary. Do not multiply alpha twice.

### Assemblies and dependency direction

Names omit `Aibou.`. Arrows point from consumer to dependency. These are
existing projects unless marked **candidate**.

| Consumer → inputs | Boundary |
|---|---|
| `Input` → Platform, Core | Physical and virtual devices, actions, rebinding, pressure and tilt where available |
| `Drawing` → Core, Abstractions | Paths, constructive geometry, measurement, brushes, masks, text, raster edits, immediate commands and reusable display lists |
| `Surfaces` → Drawing, Input, Platform | Pixel and GPU targets, composition, dirty regions, focus and hit testing |
| `Drawing.Software` → Drawing, Surfaces | Managed reference rasterization without a GPU |
| `Drawing.Gpu` → Drawing, Surfaces, Rhi, Shaders | First-party accelerated drawing without Rendering or World |
| `Plugin.Skia` **candidate** → Drawing, optional Surfaces, Skia | Interoperability or comparison only; the revised brief supersedes Skia as the required reference backend |
| `UI` and `Plugin.Avalonia` → Surfaces, Input, Platform | Peer consumers for HUDs and richer layouts, not dependencies of one another |
| Viewport host **candidate** → chosen toolkit, Surfaces, Rendering | Embed a scene without making UI, Drawing or the Avalonia plugin depend on World |
| `Animation.Vector` → Animation, Drawing | Symbols, morphing and editable vector animation |
| `Animation.Motion` **candidate** → Animation, Drawing | Lower thirds, animated type, masks and broadcast graphics; not motion capture |
| `Ink` **candidate** → Input, Drawing | Capture, smooth and interpret strokes; pressure curves, dynamics and optional recognition |

Use existing `Animation.Curves` inside Animation for shared timing. Do not
put authoring documents or undo in Drawing. Preserve the raster pencil and
correction work in [ADR-0019](ADR-0019-geometry-guided-2d-animation.md) and
the sequencing, media and export boundaries in [ADR-0018](ADR-0018-virtual-production.md).

## Consequences

Two hosting directions require separate tests. Open a controller-driven
inventory, drag outside its bounds, rotate a model under a translucent edge,
resize and close it. Check focus, alpha, unchanged-region uploads and resource
retirement. Repeat in a desktop inspector. A browser HUD passing does not
establish NativeAOT or browser support for the Avalonia plugin.

## Open questions

* Which backends can share textures, clipping and fences with a desktop host?
* What shaping, fallback fonts, IME and screen-reader support does each host
  need before it can present text-heavy screens?
