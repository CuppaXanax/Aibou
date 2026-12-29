# Aibou Prototype Evaluation (Historical)

> [!NOTE]
> This article records the evaluation of the original Aibou prototype, measured on .NET 10 with a Native AOT interop layer. It is retained as historical context and does not describe the current architecture. The engine now targets .NET 11 (`net11.0`), and the Native AOT COM-style ABI (`Aibou.Interop.Native` / `Aibou.Native.dll`) and its Rust and C++ consumers have been removed. For current architecture and status, see [Architecture](architecture.md) and the [Capability Matrix](capability-matrix.md). For current measurements, see [Performance baseline](performance-baseline.md).

## 1. Test environment and methodology (prototype)

- **Hardware:** Windows 11 ARM64 (`win-arm64`) (Hardware D3D12, SM 6.6, Bindless Tier 3, DXR Tier 1.1, Mesh Shader Tier 1.0).
- **Runtime & Compilers:** .NET 10 SDK (`10.0.404`), Native AOT (`Microsoft.DotNet.ILCompiler 10.0.15`), MSVC 14.44 ARM64 (`cl.exe` / `link.exe`), Rust (`rustc` release profile), DXC (`dxc.exe`).
- **Methodology:**
  - Steady-state CPU frame times and managed allocations are measured per frame inside `FrameProfilerMiddleware` using `Stopwatch.GetTimestamp()` and `GC.GetAllocatedBytesForCurrentThread()`.
  - GPU frame times are measured directly on the D3D12 Direct queue via `ID3D12QueryHeap` (`D3D12_QUERY_TYPE_TIMESTAMP`) resolved into a triple-buffered readback buffer.
  - Native ABI dispatch latency is measured over 100,000 consecutive `IAibouEngine::GetFrameStats` vtable invocations from both Rust and C++20 release binaries against the Native AOT shared library.

## 2. Measured results (prototype)

| Benchmark | Metric | Measured Result |
|---|---|---|
| **Managed ReferenceApp (Steady-State, 340 frames @ 1280x720 D3D12)** | CPU Frame Time (avg / p50 / p95 / p99 / max) | `0.522 ms` / `0.344 ms` / `1.790 ms` / `2.691 ms` / `4.564 ms` |
| **Managed ReferenceApp (Steady-State)** | GPU Frame Time (D3D12 timestamp query) | `0.244 ms` |
| **Managed ReferenceApp (Steady-State)** | Steady-State Engine Managed Allocations | **0 B/frame** (352 B total across 340 frames, exclusively from 1-time async asset GPU upload on frame 51) |
| **xUnit Zero-Alloc Regression Test (60 frames, animated VRM + RenderGraph)** | Total Managed Allocations / Gen0 Collections | **0 bytes** / **0 Gen0** |
| **Managed ReferenceApp + 2 MiB/frame Gameplay Churn (`--gc-stress`)** | CPU Frame Time (avg / p50 / p95 / p99 / max) | `0.438 ms` / `0.338 ms` / `0.927 ms` / `3.192 ms` / `3.721 ms` |
| **Rust Native Consumer (`Aibou.Interop.Native.dll`, 60 frames @ 640x360)** | COM VTable Dispatch Cost (100k calls) | **23.4 ns/call** |
| **C++20 Native Consumer (`Aibou.Interop.Native.dll`, 60 frames @ 640x360)** | COM VTable Dispatch Cost (100k calls) | **17.6 ns/call** |
| **C++20 Native Consumer (60 frames @ 640x360)** | CPU / GPU Frame Time | `0.291 ms` / `0.203 ms` |

### Finding: hidden C# closure hoisting
During initial profiling of `D3D12RHIDevice.UploadBufferData<T>`, we observed an unexpected **288 B/frame** allocation (48 bytes × 6 upload calls/frame) despite taking the zero-allocation `UPLOAD` heap branch. Root cause: a capturing lambda in the cold `else` branch (staging upload for `DEFAULT` heaps) caused the C# compiler to hoist the closure display class allocation to the top of the method. Extracting the cold branch into a `[MethodImpl(MethodImplOptions.NoInlining)]` helper immediately dropped steady-state engine allocations to **0 bytes/frame**. This reinforces that zero-alloc managed engine code requires automated allocation regression tests (`GC.GetAllocatedBytesForCurrentThread()`), not visual inspection alone.

## 3. Assessment against key questions

### Developer experience
**Verdict: Strong.** `AibouHostBuilder` preserves XNA-like startup clarity (~15 lines to configure D3D12, content, animation, renderer, custom passes, and middleware) while exposing explicit RHI, Render Graph, and memory budgets underneath.

### Extensibility
**Verdict: Demonstrated.** Both `CustomOverlayRenderPass` (`IRenderPass`) and `ProceduralAssetContentProvider` (`IContentProvider`) were authored in the Reference Application using only public APIs and composed without modifying or forking any core engine assembly.

### Rendering scalability
**Verdict: Architecturally sound, implementation-heavy.** The RHI (`BindlessDescriptorIndex`, multi-queue, `DrawIndexedIndirect`, `DispatchIndirect`, capability tiers), Render Graph (transient resource pooling, automatic barriers), and Content (`MeshletCluster` layout, prev/curr bone palettes, motion-vector MRT) cleanly accommodate Nanite-class virtualized geometry and DXR hybrid ray tracing without redesigning core contracts. However, building a production Nanite/Lumen equivalent remains a multi-year engineering investment regardless of language.

### Interoperability (removed Native AOT ABI prototype)
**Verdict at the time: viable.** The prototype has since been removed to keep a single managed public surface; see the Language-neutral Native AOT projections row in the [Roadmap](roadmap.md). Compiling the exact same managed engine assemblies with .NET 10 Native AOT produced a standalone ARM64 shared library (`Aibou.Interop.Native.dll`) with zero trim warnings. Both Rust (`23.4 ns/call`) and C++20 (`17.6 ns/call`) consumed `IAibouEngine` via `QueryInterface` / `AddRef` / `Release` and rendered 60 frames on D3D12 identically to C#. The primary friction point is maintaining strict AOT/trimming discipline (no runtime `Reflection.Emit` or unbounded dynamic DI).

### Architectural economics
**Verdict: Worth the boundary cost at subsystem scale, dangerous if over-fragmented.** Decoupling `Aibou.Animation` from `Aibou.Rendering` via `IDeformationProvider` in `Aibou.Core` paid off immediately (clean tests, independent pose history, zero circular references). Over-abstracting inside hot loops (e.g., per-draw virtual wrappers or per-resource managed objects) would relocate complexity and hurt performance; keeping handle-based structs inside subsystems avoided that trap.

## 4. Conclusions

The prototype supported continuing with a managed-first engine. The conclusions below are stated as of the prototype measurement.

- **What the prototype demonstrated:** C# on .NET 10 + `TerraFX.Interop.Windows` + Native AOT can drive Direct3D 12 with **0 steady-state managed allocations**, sub-millisecond CPU frame submission, clean subsystem modularity, and ~20 ns COM-style native interop for Rust and C++ consumers from a single codebase.
- **Where challenges remain:**
  1. **GC tail latency under pathological gameplay workloads:** While the engine allocates 0 bytes/frame, an undisciplined gameplay layer that pins objects or spikes Gen2 heap size (>100s of MB of long-lived object graphs) can still induce multi-millisecond background GC pauses. Mitigations include .NET Server/DATAS GC tuning, `GC.TryStartNoGCRegion` for latency-critical frames, and exposing engine arenas to advanced gameplay code.
  2. **Console & mobile platform certification:** Native AOT on Windows/Linux/macOS is mature, whereas proprietary console toolchains (PS5, Switch) still require custom LLVM/platform runtime integration.
  3. **Debugging & GPU tooling:** RenderDoc / PIX work seamlessly with `Aibou.RHI.D3D12`, but mixed C#/Native AOT debugging requires symbol discipline.

**Summary:** The prototype showed that C# can serve as the engine's systems language with zero steady-state engine allocations and explicit GPU control. The remaining risks listed above (GC tail latency, console toolchains, mixed-mode debugging) continue to apply to the current .NET 11 engine.

## See also

- [Architecture](architecture.md)
- [Capability Matrix](capability-matrix.md)
- [Performance baseline](performance-baseline.md)
- [ADR-0005: COM-inspired Native AOT ABI](adr/ADR-0005-com-inspired-native-aot-abi.md) (historical)
