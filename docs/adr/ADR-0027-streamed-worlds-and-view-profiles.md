# ADR-0027: Streamed world authoring and independent view profiles

## Status

Proposed. Extend the existing level cooker and view integrations, not the
number of simulation worlds.

## Context

Two players travel in opposite directions. A portal shows a third district
with different lighting, materials and resolution. One camera crosses a cell
boundary. Which assets can unload? Which view owns the exposure history?
Streaming, coordinate precision and visual style answer different questions.

## Decision

**Cook shared content once; request residency and presentation per view.**
Keep three independent choices:

1. **Partition at authoring time.** Build on existing diffable levels,
   prefab variants and overrides. Track asset dependencies, generate cell
   manifests, validate cross-cell references and prepare target-specific
   textures, collision, LODs and distant cell proxies. Supply selectable
   data layers. A visual level, animation or material editor and a command-line
   cook must agree on the same source revision and diagnostics.
2. **Manage residency at runtime.** Existing Levels streaming, asynchronous
   activation, hysteresis and persistence hooks are not automatic partition
   cooking. Combine active requests under explicit budgets. An auxiliary
   view can request a proxy without activating a second population. Unload
   only after the last required use. Keep Core's double-precision global
   anchor and local floating origin separate from cell identity. A globe
   with geographic overlays is not seamless planet-scale terrain.
3. **Resolve a look per view.** Start with global defaults, apply camera and
   spatial overrides with explicit priority and blend rules. Interpolate
   compatible values; switch discrete features only at prepared boundaries.
   A retro profile may need other assets, geometry, lighting and resolution,
   not just a color filter. Validate before swapping, keep the last good
   view on failure, invalidate incompatible history and retire resources
   after their final fence.

### Assemblies and dependency direction

Names omit `Aibou.`. Arrows point from consumer to dependency.

| Consumer → dependencies | Existing boundary and proposed use |
|---|---|
| `Cooker` → Content, Levels, Core, Audio | Existing tool outside `src`; extend for partition, dependencies, proxy and platform recipes |
| `Levels` → World, Content, Core | Existing prefabs and streaming; consume cooked cells and layer selections |
| `Levels.Rendering` → Levels, World.Rendering; `Levels.Physics` → Levels, Physics | Existing bridges for visual and collision activation |
| Geospatial import → Content, Core math; terrain and foliage adapters → Levels, Rendering | Proposed optional GIS tiles, terrain LOD, vegetation placement and wind, below gameplay |
| `Rendering` → Rhi, Shaders, Content, Surfaces | Existing material and post-process infrastructure; no separate post-processing assembly |
| View host → Rendering, selected residency sources and Input | Proposed camera, split-screen, portal or stereo requests; not another simulation driver |

The material pitch **amends [ADR-0008](ADR-0008-unified-pbr-and-npr-rendering.md)**.
Use existing material domains, [stages](../../src/graphics/Aibou.Rendering/PostProcess/PostProcessStage.cs),
profiles and volumes. Distinguish surface, fullscreen, decal, volume, canvas
and optional particle inputs. Declare color space before temporal processing,
before tone mapping and after tone mapping. Keep bloom, temporal history,
reflections and depth of field in the [render graph](ADR-0003-render-graph-and-scalability.md).
Do not require Drawing to import Rendering for a custom brush. Prove live
profile transitions separately from the existence of the profile types.

## Consequences

Independent views can increase residency and rendering cost. Drive a city
route with crowds, vehicles, audio and particles. Add a portal, change one
look and then close it. Measure frame tails, hitches, memory, uploads and
history resets; check one simulation advance and no premature cell release.
Use [ADR-0022](ADR-0022-persistent-populations.md) for offscreen residents.

Desktop Linux and Vulkan projects now exist alongside Windows/D3D12 and
Web/WebGPU. Android, Apple/Metal, console and XR support remain separate
platform proposals, not consequences of multi-view rendering. OpenXR would
need a provider for tracked input, view timing and stereo presentation.

## Open questions

* How far apart can simultaneous views be before one local origin fails?
  Which views may request simulation rather than presentation alone?
* Which profile changes require re-cooking? How do we cap recursive views
  and prioritize distant proxies when the requested assets exceed the budget?
