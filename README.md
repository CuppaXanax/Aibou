# Aibou: A Modern Managed Game Engine

Aibou explores the feasibility of a general-purpose, AAA-capable game engine written primarily in modern C# and .NET 10 — combining Unreal-class systems architecture, XNA-like developer ergonomics, ASP.NET Core-inspired composability, and a COM-inspired binary ABI for native consumption via Native AOT.

## Solution Structure

| Project | Role |
|---|---|
| `src/Aibou.Abstractions` | Lean, zero-dependency cross-subsystem contracts and spatial primitives (`IDeformationProvider`, `DeformationHandle`, `DeformationFrameData`, `Color4`, `BoundingBox`, `BoundingSphere`, `Transform`). |
| `src/Aibou.Core` | ASP.NET Core-inspired hosting/DI (`AibouHostBuilder`), static memory provisioning (`LinearArena`, `UnmanagedPool<T>`, `FixedRingQueue<T>`, `MemoryBudgetTracker`), and zero-alloc `FrameProfiler`. |
| `src/Aibou.Rhi` | Backend-independent Rendering Hardware Interface contracts (explicit barriers, Graphics/Compute/Transfer queues, bindless descriptor indices, indirect execution, RT/MeshShader capability tiers, DXC shader compiler). |
| `src/Aibou.Rhi.D3D12` | Direct3D 12 backend using `TerraFX.Interop.Windows` + `dxc.exe` with hardware adapter selection, WARP fallback, GPU timestamp queries, and bindless SRV heap. |
| `src/Aibou.Content` | Decoupled asset & content pipeline: typed `AssetHandle<T>`, async loading, LRU eviction, `.aiboubin` binary codec, LOD + meshlet preprocessing, and Native AOT-safe glTF 2.0 + VRM 1.0 importers. |
| `src/Aibou.Animation` | Independent skeletal & morph-target animation subsystem (zero renderer dependency) exposing double-buffered prev/curr poses via `IDeformationProvider`. |
| `src/Aibou.Rendering` | Extensible zero-alloc `RenderGraph` with automatic barrier synthesis, PBR + VRM 1.0 MToon shading, shadows, motion vectors, ACES HDR post-processing, and conventional LOD selection. |
| `src/Aibou.Interop.Native` | Single-implementation Native AOT shared library (`Aibou.Interop.Native.dll`) exposing a COM-inspired vtable ABI (`include/aibou_abi.h`). |
| `samples/Aibou.Samples.ReferenceApp` | Managed C# reference application using only public APIs (glTF 2.0 PBR, VRM 1.0 MToon + animation + expressions, custom `IRenderPass`, custom `IContentProvider`, async streaming, LOD selection, GC stress harness). |
| `samples/native-rust` | Idiomatic safe Rust RAII consumer driving `Aibou.Interop.Native.dll`. |
| `samples/native-cpp` | Idiomatic C++20 `AibouPtr<T>` RAII consumer driving `Aibou.Interop.Native.dll`. |
| `tests/Aibou.Tests` | xUnit test suite including a 0-byte steady-state managed allocation regression test on D3D12. |

## Architecture & Evaluation Deliverables

- [Architecture & Subsystem Dependency Diagram](docs/architecture.md)
- [ADR-0001: Managed-First Hosting & Static Provisioning](docs/adr/ADR-0001-managed-first-hosting-and-memory.md)
- [ADR-0002: RHI & Direct3D 12 Backend](docs/adr/ADR-0002-rhi-and-d3d12-backend.md)
- [ADR-0003: Extensible Render Graph & Scalability](docs/adr/ADR-0003-render-graph-and-scalability.md)
- [ADR-0004: Content Pipeline & Independent Animation](docs/adr/ADR-0004-content-and-animation-decoupling.md)
- [ADR-0005: COM-Inspired Native AOT ABI](docs/adr/ADR-0005-com-inspired-native-aot-abi.md)
- [ADR-0006: .NET Ecosystem Evaluation](docs/adr/ADR-0006-ecosystem-evaluation.md)
- [Rendering & Engine Capability Matrix](docs/capability-matrix.md)
- [Staged Roadmap Toward AAA Rendering](docs/roadmap.md)
- [Performance Measurements & Critical Assessment](docs/evaluation.md)

## Quick Start (Windows ARM64 / x64)

```powershell
# Run unit & zero-allocation regression tests
dotnet test tests\Aibou.Tests\Aibou.Tests.csproj -c Release

# Run managed C# Reference Application on Direct3D 12
dotnet run --project samples\Aibou.Samples.ReferenceApp\Aibou.Samples.ReferenceApp.csproj -c Release -- --frames 360 --dump-frame

# Run GC stress benchmark (2 MiB/frame gameplay churn)
dotnet run --project samples\Aibou.Samples.ReferenceApp\Aibou.Samples.ReferenceApp.csproj -c Release -- --frames 360 --gc-stress

# Publish Native AOT shared DLL (inside MSVC developer prompt)
dotnet publish src\Aibou.Interop.Native\Aibou.Interop.Native.csproj -c Release -r win-arm64 -p:IlcUseEnvironmentalTools=true

# Run Rust native consumer against Aibou.Interop.Native.dll
cargo run --manifest-path samples\native-rust\Cargo.toml --release
```
