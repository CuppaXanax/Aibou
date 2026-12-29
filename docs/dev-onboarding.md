# Developer Onboarding (Building Aibou from Source)

This guide covers setting up a machine to build the full `Aibou.slnx` solution from source across all first-class targets — Windows (D3D12), Linux (Vulkan), and Web (WebGPU / `browser-wasm`) — including native C++ plugins (`jrouwe/JoltPhysics v5.3.0`).

## Windows 11 Prerequisites (WinGet)

Install the native and .NET toolchains with WinGet Configuration:

```powershell
winget configure -f tools\dev-toolchain.dsc.yaml
```

Or install each package individually with `winget`:

```powershell
winget install --id Microsoft.DotNet.SDK.11 --exact
winget install --id Kitware.CMake --exact
winget install --id Ninja-build.Ninja --exact
winget install --id Microsoft.VisualStudio.2022.BuildTools --exact
```

> **Visual Studio C++ workload:** Ensure the **Desktop development with C++** workload (MSVC `cl.exe` or `clang-cl` + Windows 11 SDK) is installed in Visual Studio Installer so `src/plugins/Aibou.Plugin.Jolt` can compile `jrouwe/JoltPhysics` from source.

## .NET WebAssembly / Emscripten Workload (Required)

WebGPU / `browser-wasm` is a first-class engine target, and `Aibou.slnx` builds `browser-wasm` hosts and the static `aibou_jolt.a` WebAssembly archive by default. Installing `wasm-tools` is a **hard requirement** before your first solution build:

```powershell
dotnet workload install wasm-tools
```

This installs the matching .NET Emscripten SDK (`Microsoft.NET.Runtime.Emscripten.*`) automatically — no separate `emsdk` install is needed.

## Repository Git Hooks

Enable the repository `main` pre-commit build gate (verifies full `Aibou.slnx` Release + Debug builds before committing code changes to `main`):

```powershell
git config core.hooksPath .githooks
```

## First Build & Verification

```powershell
dotnet build Aibou.slnx -c Release
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj -c Release --no-build
```

See [public naming conventions](naming-conventions.md) for API acronym casing rules (`VFX`, `PCG`, `RHI`, `UI`, `RGBA`, `UV`, `UDP`, `IO` vs. `Gpu`, `Cpu`, `Api`, `Id`, `Json`).
