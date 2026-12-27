# ADR-0009: Layered Opt-In Composition and the Standalone-Floor Invariant

## Status
Accepted

## Context
General-purpose engines frequently trap developers into a single opinionated gameplay and rendering model: if you want to build a 2D tilemap/sprite game or a custom voxel chunk renderer, you end up fighting 3D scene graphs, default forward/deferred passes, and heavy entity frameworks you never asked for. Conversely, thin graphics frameworks leave teams to rebuild hosting, asset streaming, animation, and world simulation from scratch when scaling up to 3D titles.

## Decision
Establish the **Standalone-Floor Invariant** across Aibou's `AibouHostBuilder` composition model:

> Every architectural layer in Aibou must be a self-contained floor a game can build on using only public APIs, without paying CPU/GPU/memory cost for or fighting any layer above it.

Specifically:
1. **Floor 0 — Platform & Explicit RHI (`Aibou.Platform`, `Aibou.RHI`, `Aibou.Core`):** Windowing, DPI, zero-alloc keyboard/mouse/gamepad input, memory arenas, and explicit GPU queues/resources.
2. **Floor 1 — Bare RenderGraph & Content (`.AddRenderGraph()`, `.AddContentSystem()`):** Drives `BeginFrame → CompileAndExecute(IRenderPass[]) → Submit → Present` with **zero 3D shaders compiled and zero 3D buffers allocated**. Ideal for 2D sprite/tilemap renderers, custom voxel chunk renderers, or bespoke compute pipelines.
3. **Floor 2 — Standard 3D PBR/NPR Renderer & Animation (`.AddStandard3DRenderer()`, `.AddAnimationSystem()`):** Opts into built-in shadow, geometry, and post-process passes plus skeletal/morph animation.
4. **Floor 3 — World Simulation & Application Runtime (`.AddWorld()`, `.AddRuntime()`):** Opts into ECS + `Actor` simulation and stack-based `IGameScene` mode/lifetime management (`Title → Gameplay → PauseOverlay`), `GameClock`, and console-ready `IAppLifecycle` (`Running`, `Constrained`, `Suspended`, `Terminating`).

## Verification Invariant
The test suite must continuously verify both ends of the spectrum:
- A minimal 2D/custom-pass application using `.AddRenderGraph()` with no `Aibou.World`, no `Aibou.Content`, and no 3D shaders compiles, renders pixels to the GPU, and allocates **0 bytes/frame** in steady state.
- A full 3D PBR/VRM application using `.AddStandard3DRenderer()`, `.AddAnimationSystem()`, and `.AddWorld()` runs on the exact same host and RHI with **0 bytes/frame** steady-state allocations.
