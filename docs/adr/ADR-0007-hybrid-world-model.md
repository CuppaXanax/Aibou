# ADR-0007: First-Party Optional Hybrid World Model (`Aibou.World`)

## Status
Accepted

## Context
Aibou's core subsystems (`Aibou.Abstractions`, `Aibou.Core`, `Aibou.Rhi`, `Aibou.Rendering`, `Aibou.Content`, `Aibou.Animation`) intentionally avoid mandating a gameplay object model. However, building real games directly against raw `RenderScene` integer handles (`uint instanceId`) does not scale ergonomically.

## Decision
Provide an **optional, first-party Dual-Gear NT-Executive World Model** (`Aibou.World`) layered cleanly on top of the core engine:

1. **Kernel Object Manager (`EntityId` + `readonly struct Entity`):** Every entity is a 32-bit generational handle (`EntityId`) backed by statically provisioned `TransformStorage`. `world.Spawn()` returns a zero-allocation `readonly struct Entity` handle view wrapping `(World, EntityId)`.
2. **Gear 1 ("Brrrrr" — Unmanaged Sparse-Set Tables):** `world.Table<T>()` (`where T : unmanaged`) stores components densely in contiguous `T[]` arrays with O(1) sparse lookup and `Span<T>` iteration via phase-scheduled `IWorldSystem`s — enabling 100,000+ entities with **0 B/frame** managed allocations.
3. **Gear 2 (Ergonomic C# Behaviors & `Actor` Facade):** Hero entities attach idiomatic C# `IEntityBehavior`s (`ModelComponent`, `AnimatorComponent`, `CameraComponent`, `DirectionalLightComponent`) or use the optional `AActor`-style `Actor` facade (`world.SpawnActor<T>()`), which holds zero duplicated transform state and forwards directly to `Entity`.
4. **Explicit Phase Scheduler:** `World.Tick` owns the simulation clock (`FixedTimestep`, `TimeScale`, `IsPaused`) and executes `PrePhysics → FixedPhysics (accumulator) → PostPhysics → TransformPropagation → RenderSync → DeferredDespawn`.
5. **Zero Core Coupling:** `Aibou.World` references core subsystems (`Aibou.Rendering`, `Aibou.Animation`, `Aibou.Content`), never the reverse. Teams that prefer a custom simulation can omit `.AddWorld()` entirely.

## Consequences
- **Positive:** XNA/Unreal-like gameplay ergonomics without pointer-chasing transform trees or per-frame sync allocations; clean foundation for Milestone 2 gameplay systems (input, physics, audio, serialization).
- **Negative:** Adds a thin facade layer (`Actor` + `ActorComponent` managed objects) at spawn time; steady-state tick remains zero-alloc.
