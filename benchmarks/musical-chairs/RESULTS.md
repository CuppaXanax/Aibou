# Hawthorne Memorial Institute for Applied Musical Chairs

> Generated 2026-12-30 12:04:04 -08:00 on Windows ARM64. Power: Windows BatteryStatus.PowerOnline=True. Each thread-count batch ran serially.

Workload: 100,000 participants, 100,000 chairs, SplitMix64 seed `0x484D494D43483101`, 20 warmup ticks and 120 measured ticks/revision. Timings include a per-tick FNV-1a digest. See [SPEC.md](SPEC.md) for rules and this script for the run procedure.

Contenders: Aibou CoreCLR, Aibou NativeAOT, Aibou csharpc (LLVM 20), Raw C# csharpc (LLVM 20), Rust DOD, and Rust Bevy ECS.

## Single-thread scorecard (`--threads 1`)

Each row reports V8 (the full V1–V8 workload). p50/p99 are per measured tick; cold startup is a separate process probe.

| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | 28.279 | 32.049 | 35.15 | 120.25 | 0.00 | 0.02 | 59.30 | 727 | `1AE6DDAA3C17871D` |
| Aibou NativeAOT | 27.794 | 32.239 | 35.34 | 102.37 | 0.00 | 1.61 | 94.32 | 727 | `1AE6DDAA3C17871D` |
| Aibou csharpc (LLVM 20) | 14.629 | 20.052 | 66.53 | 67.95 | 0.00 | 2.69 | 70.22 | 727 | `1AE6DDAA3C17871D` |
| Raw C# csharpc (LLVM 20) | 14.677 | 19.299 | 66.02 | 49.32 | 0.00 | 0.45 | 50.81 | 686 | `1AE6DDAA3C17871D` |
| Rust DOD | 13.327 | 16.746 | 73.81 | 34.25 | n/a | 0.31 | 21.83 | 719 | `1AE6DDAA3C17871D` |
| Rust Bevy ECS | 16.189 | 23.627 | 59.11 | 56.92 | n/a | 1.02 | 20.64 | 1003 | `1AE6DDAA3C17871D` |

## Multi-core scorecard (`--threads 8`)

| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | 25.778 | 28.627 | 38.72 | 124.62 | 0.00 | 0.02 | 51.76 | 727 | `1AE6DDAA3C17871D` |
| Aibou NativeAOT | 26.619 | 30.482 | 37.30 | 102.95 | 0.00 | 1.61 | 26.73 | 727 | `1AE6DDAA3C17871D` |
| Aibou csharpc (LLVM 20) | 13.325 | 16.603 | 74.02 | 60.95 | 0.00 | 2.69 | 24.53 | 727 | `1AE6DDAA3C17871D` |
| Raw C# csharpc (LLVM 20) | 13.043 | 16.524 | 75.80 | 53.07 | 6099.60 | 0.45 | 22.48 | 686 | `1AE6DDAA3C17871D` |
| Rust DOD | 12.811 | 15.256 | 78.30 | 34.66 | n/a | 0.31 | 19.47 | 719 | `1AE6DDAA3C17871D` |
| Rust Bevy ECS | 13.933 | 17.273 | 71.06 | 57.77 | n/a | 1.02 | 18.01 | 1003 | `1AE6DDAA3C17871D` |

## Digest parity

Every V1–V8 digest is checked against the canonical values and across all contenders at both thread counts. V8 rollback/replay must also match.

| Revision | 1-thread FNV-1a | 8-thread FNV-1a |
|---:|---|---|
| V1 | `5DDF00057C6E9F02` | `5DDF00057C6E9F02` |
| V2 | `1FC34DFD737DB437` | `1FC34DFD737DB437` |
| V3 | `96F9C69BB9B8F8E1` | `96F9C69BB9B8F8E1` |
| V4 | `558384E9CD2B27EE` | `558384E9CD2B27EE` |
| V5 | `DEF04F4692893444` | `DEF04F4692893444` |
| V6 | `FB8045512357077B` | `FB8045512357077B` |
| V7 | `D68DC125CB29FE02` | `D68DC125CB29FE02` |
| V8 | `1AE6DDAA3C17871D` | `1AE6DDAA3C17871D` |

Aibou csharpc status: Compiled actual MusicalChairs.Aibou.dll with csharpc -O2. D:\gamedev\aibou\benchmarks\musical-chairs\csharp-aibou\bin\Release\net11.0\MusicalChairs.Aibou.dll(1,1): warning CSLLVM0006: stack traces list the frames of the program's own code and of the libraries compiled from IL as .NET does, but the frames of the .NET library code csharpc implements itself only for common members (an exception thrown by, or passing through, other BCL code shows fewer "   at ..." lines)

Aibou CoreCLR used Release with `DOTNET_TieredPGO=1`; NativeAOT used `dotnet publish -c Release -r win-arm64 -p:PublishAot=true`. `Aibou csharpc` compiles the actual project-built `MusicalChairs.Aibou.dll` (including Aibou.Core and Aibou.World) with `-O2`; the raw C# row compiles its separate source control.

Rust builds used `--release`; DOD uses Rayon range passes and Bevy uses a configured multi-thread task pool plus parallel ECS component application. Lines of gameplay code exclude blank/comment-only lines. Binary size is the main executable/module.