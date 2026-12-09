# ADR-0006: Existing .NET Game Engine & Library Ecosystem Evaluation

## Status
Accepted

## Context
Before implementing Aibou subsystems from scratch, we evaluated existing .NET game engines and low-level libraries to determine what should be reused, adapted, or built independently.

## Evaluation Summary

| Project / Library | Strengths | Architectural Fit & Gaps for Aibou | Recommendation |
|---|---|---|---|
| **MonoGame / FNA** | Proven XNA developer ergonomics, wide platform reach, simple content pipeline. | Legacy state-machine GraphicsDevice model (DX11/OpenGL-era), no explicit RHI barriers, no bindless descriptors, no render graph, no multi-queue/RT/meshlet path, coupled to XNA `Game` loop. | **Adopt ergonomics only.** Match XNA's simplicity at the top-level API, but build a modern explicit RHI and Render Graph underneath. |
| **Stride (Xenko)** | Full C# engine with PBR, scene/ECS, asset compiler, multi-backend graphics. | Tightly coupled to its own ECS, scene graph, editor, and legacy GraphicsContext abstraction; heavy managed allocations in older paths; difficult to strip into gameplay-agnostic Native AOT subsystems. | **Do not adopt as core.** Study its shader mixin and asset pipeline ideas, but maintain Aibou's strict subsystem decoupling. |
| **TerraFX.Interop.Windows** | Zero-overhead, blittable, Native AOT-compatible direct COM bindings for Direct3D 12, DXGI, and Win32 (`ComPtr<T>`, exact C++ vtable calls, no runtime marshaling). | Windows-only; low-level unsafe C# API. | **Reuse** inside `Aibou.Rhi.D3D12` (isolated behind `Aibou.Rhi` contracts). |
| **Silk.NET / Vortice.Windows** | Broad bindings (Vulkan, D3D12, SDL, GLFW). | Vortice wraps COM in managed classes (GC overhead per object); Silk.NET's dynamic loader adds reflection/AOT friction unless carefully trimmed. | **Prefer TerraFX** for D3D12 hot-path zero-alloc + Native AOT cleanliness; consider Silk.NET or raw `LibraryImport` for a future Vulkan backend. |
| **System.Numerics (`Vector3`, `Matrix4x4`, `Quaternion`)** | Hardware-intrinsic SIMD acceleration (SSE/AVX on x64, AdvSIMD/NEON on ARM64), built into BCL, Native AOT-ready. | Lacks some game-specific helpers (frustum, AABB, dual quaternions). | **Reuse** as canonical math primitives, extended with lightweight `Aibou.Core.Math` value types (`BoundingBox`, `BoundingSphere`, `Frustum`, `Transform`). |
| **SharpGLTF** | Mature glTF 2.0 reader/writer. | Pulls in large dependency graph and allocates heavily during parsing; VRM 1.0 (`VRMC_vrm`, `VRMC_materials_mtoon`) requires custom extension handling. | **Implement lean, Native AOT-friendly glTF 2.0 + VRM 1.0 importer** using `System.Text.Json` (source-generated) directly into Aibou's decoupled runtime asset types. |
| **Microsoft.Extensions.DependencyInjection** | Familiar ASP.NET Core DI patterns. | Reflection-heavy default container can conflict with Native AOT trimming if misused; per-scope allocations on hot paths. | **Implement lightweight, AOT-safe `AibouHostBuilder`** modeled directly after ASP.NET Core's API surface, resolving all services once at startup. |

## Decision
Reuse `System.Numerics` and `TerraFX.Interop.Windows` (confined strictly to `Aibou.Rhi.D3D12`), while building `Aibou.Core`, `Aibou.Rhi`, `Aibou.Rendering`, `Aibou.Content`, `Aibou.Animation`, and `Aibou.Interop.Native` cleanly for zero-allocation hot paths, strict subsystem isolation, and Native AOT compatibility.
