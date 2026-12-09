# ADR-0001: Managed-First Hosting, Static Provisioning, and GC Transparency

## Status
Accepted

## Context
Traditional C# game engines either wrap a native C++ core behind a scripting layer (Unity, Godot) or expose thin graphics wrappers with limited systems architecture (MonoGame, FNA). Aibou aims to treat C# and .NET 10 as the primary systems programming language while achieving AAA-class predictability in frame pacing and memory behavior.

Key tensions:
1. Dependency injection and middleware pipelines (like ASP.NET Core) greatly improve composability and testability, but naive per-frame DI resolution or delegate allocations destroy frame pacing.
2. Gameplay developers should be able to write idiomatic C# without fighting manual memory management, while engine internals must not contribute to Gen0/Gen1/Gen2 GC pressure during steady-state rendering.

## Decision

### 1. Cold-Path DI, Hot-Path Direct Dispatch
- `AibouHostBuilder` provides an ASP.NET Core-style registration API (`Services.AddSingleton`, `AddSubsystem`, `UseFrameMiddleware`).
- During `Build()`, all subsystems and middleware delegates are resolved once into contiguous arrays and a pre-linked `FrameDelegate` chain.
- Per-frame execution (`host.Tick(deltaTime)`) performs **zero** service lookups, **zero** boxing, and **zero** delegate allocations.

### 2. Statically Provisioned Unmanaged Core Structures
- Engine hot-path data structures live in unmanaged memory (`NativeMemory.AlignedAlloc`) or pre-allocated fixed-capacity arrays:
  - `LinearArena`: Bump allocator reset at frame boundaries.
  - `UnmanagedPool<T>`: Generational handle-indexed contiguous pool (`Handle<T>` packs 24-bit index + 8-bit generation).
  - `FixedRingQueue<T>`: Fixed-capacity ring buffer for bounded inter-thread command and upload queues.
- Every subsystem declares explicit memory budgets registered with `MemoryBudgetTracker`, enabling deterministic accounting across CPU unmanaged, GPU resident, and GPU upload domains.

### 3. GC-Transparent Boundary
- Engine subsystems target **0 bytes/frame** of steady-state managed allocations during rendering and animation evaluation (verified continuously via `GC.GetAllocatedBytesForCurrentThread()`).
- Gameplay code is unconstrained and may allocate normally; because engine internals do not pin large object graphs or churn Gen0, .NET's concurrent/background GC pauses remain short and isolated.

## Consequences
- **Positive:** Clean XNA-like startup ergonomics, full testability via mockable subsystem contracts, predictable frame times, and measurable zero-alloc engine hot paths.
- **Negative:** Engine authors must write `unsafe` / `Span<T>` / `ref struct` code in hot paths and carefully manage unmanaged lifetimes (`IDisposable`).
- **Risk:** Large gameplay allocations can still trigger Gen2 blocking pauses; we explicitly benchmark this in our GC stress evaluation.
