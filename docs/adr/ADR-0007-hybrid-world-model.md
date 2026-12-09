# ADR-0007: First-Party Optional Hybrid World Model (`Aibou.World`)

## Status
Accepted

## Context
Aibou's core subsystems (`Aibou.Abstractions`, `Aibou.Core`, `Aibou.Rhi`, `Aibou.Rendering`, `Aibou.Content`, `Aibou.Animation`) intentionally avoid mandating a gameplay object model. However, building real games directly against raw `RenderScene` integer handles (`uint instanceId`) does not scale ergonomically.

## Decision
Provide an **optional, first-party Hybrid World Model** (`Aibou.World`) layered cleanly on top of the core engine:

1. **Data-Oriented Storage Underneath:** `TransformStorage` holds all actor local/world/previous-world transforms and parent indices in a statically provisioned contiguous `TransformNode[]` array indexed by generational `ActorId` handles. Hierarchy propagation (`PropagateWorldMatrices`) and engine synchronization (`RenderScene.UpdateTransform`) execute in flat array loops with **0 steady-state managed allocations**.
2. **Ergonomic C# Facade On Top:** Gameplay authors write idiomatic C# using `World`, `Actor`, and `ActorComponent` (`world.Spawn<T>()`, `actor.Position`, `actor.SetParent(...)`, `AddComponent<ModelComponent>()`, `OnSpawn`, `OnTick`, `OnDestroy`).
3. **Zero Core Coupling:** `Aibou.World` references core subsystems (`Aibou.Rendering`, `Aibou.Animation`, `Aibou.Content`), never the reverse. Teams that prefer a pure archetype ECS or custom simulation can omit `.AddWorld()` entirely.

## Consequences
- **Positive:** XNA/Unreal-like gameplay ergonomics without pointer-chasing transform trees or per-frame sync allocations; clean foundation for Milestone 2 gameplay systems (input, physics, audio, serialization).
- **Negative:** Adds a thin facade layer (`Actor` + `ActorComponent` managed objects) at spawn time; steady-state tick remains zero-alloc.
