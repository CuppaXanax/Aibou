# ADR-0011: WebAssembly + WebGPU Second Target and VS Code Custom Editor Strategy

## Status
Accepted (Architectural Blueprint)

## Context
Building a standalone monolithic game editor consumes years of engineering effort on dockable UI, file explorers, Git integration, undo/redo, and C# editing — all capabilities that VS Code already provides at world-class quality. Meanwhile, targeting WebAssembly + WebGPU as Aibou's second platform unlocks both browser distribution and live embedded 3D viewports directly inside VS Code tabs.

## Decision

### 1. Second Platform Target: `.NET 11` WASM + WebGPU
Add two backend assemblies implementing existing Aibou contracts without modifying `Aibou.Core`, `Aibou.World`, `Aibou.Content`, `Aibou.Animation`, or `Aibou.Rendering`:
- **`src/platforms/Aibou.Platform.Web`:** Implements `IWindow`, `IInputState` (DOM pointer/keyboard/Gamepad API + `requestAnimationFrame` loop), and `IAppLifecycle` (Page Visibility API → `Running`/`Suspended`).
- **`src/graphics/Aibou.RHI.WebGpu`:** Implements `IRHIDevice` and `IRHICommandList` over WebGPU (WGSL shaders compiled from HLSL via DXC → SPIR-V → Naga/Tint, `drawIndexedIndirect`, compute pipelines, bindless emulation via storage-buffer/texture arrays).
- **Feature-Tier Degradation:** `RHIDeviceCapabilities` reports WebGPU limits (no 64-bit texture atomics, no hardware DXR); `ADR-0010` virtualized geometry gracefully falls back to hardware rasterization / conventional LODs on WebGPU, while compute frustum/Hi-Z culling and `drawIndexedIndirect` remain active.

### 2. VS Code Extension as the Primary Editor ("XNA + Visual Studio" Model)
Avoid building a standalone Editor shell. Instead, ship a lightweight VS Code extension (`tools/aibou-vscode/`) providing:
- **Custom Editors (`vscode.CustomEditorProvider`):** Clicking `.vrm`, `.glb`, `.aiboupak`, or `.level` files opens a live WebGPU/WASM Aibou viewport tab inside VS Code (running on Chromium/Dawn directly on the hardware GPU with local pointer events — zero pixel-copying IPC).
- **Live Native Bridge:** For heavy workloads exceeding WASM32's 4 GB heap or requiring native-only features (64-bit VisBuffer, multithreaded `JobScheduler`, Xbox/PC profiling), pressing `F5` launches the native D3D12 player and attaches a lightweight WebSocket/named-pipe inspector panel inside VS Code (entity tree, component values, shader hot-reload, frame profiler).

## Consequences
- **Positive:** Zero standalone Editor UI maintenance; single C# engine codebase powers native PC/console players, browser builds, and VS Code asset/level editors.
- **Negative:** Requires maintaining an HLSL → WGSL shader translation step in the asset/shader cooker and honoring WASM32 memory budgets for editor-hosted scenes.
