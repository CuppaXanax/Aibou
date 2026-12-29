# ADR-0038: Defer unified runtime material evaluation

## Status

Proposed, deferred. No implementation scheduled. Extends
[ADR-0035](ADR-0035-programmable-material-surfaces.md).

## Context

[Typed materials](../rendering/typed-materials.md) can evaluate C# layers
once in UV space and share the resulting maps across raster and ray paths.
Bindless shaders can also read generated parameter blocks directly. Neither
mechanism makes an arbitrary C# layer run at every fragment and ray hit.

The gap matters when a surface depends on information unavailable at bake
time, such as the current world normal of animated armor collecting rain.
It does not justify a new compiler for static masks and texture blends.

## Decision

Keep explicit UV baking and programmable shaders. Revisit when a playable
scene needs the same dynamic material in raster, reflections and indirect
lighting, and maintaining separate implementations causes visible divergence
or unacceptable rebaking costs.

## Proposed direction if reopened

1. Define a portable subset of C# surface functions and shared inputs.
   Reuse the shader generator and typed layouts. Diagnose unsupported
   operations rather than silently substituting a stock material.
2. Run that subset in raster shading and on the CPU. Share opacity with
   depth and shadow passes. Define texture LOD when derivatives are absent.
3. Dispatch by material at GPU ray hits, including secondary hits, with
   the same instance overrides. Invalidate affected history on changes.
4. Compare animated, masked and view-dependent examples across paths.
   Measure image error, shader variants, frame time and memory against
   baked materials before enabling the path by default.

Automatic partitioning into baked and live layers is a separate decision.

## Consequences

Static materials retain predictable runtime costs. Dynamic effects may
still need path-specific code, and a raster-only effect may be absent from
reflections or indirect lighting. Document those differences per effect.
