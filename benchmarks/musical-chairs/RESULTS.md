# Hawthorne Memorial Institute for Applied Musical Chairs

> Generated 2026-12-30 11:20:13 -08:00 on Windows ARM64. Power: Windows BatteryStatus.PowerOnline=True. Each thread-count batch ran serially.

Workload: 100,000 participants, 100,000 chairs, SplitMix64 seed `0x484D494D43483101`, 20 warmup ticks and 120 measured ticks/revision. Timings include a per-tick FNV-1a digest. See [SPEC.md](SPEC.md) for rules and this script for the run procedure.

Contenders: Aibou CoreCLR, Aibou NativeAOT, Aibou csharpc (LLVM 20), Raw C# csharpc (LLVM 20), Rust DOD, and Rust Bevy ECS.

## Single-thread scorecard (`--threads 1`)

Each row reports V8 (the full V1–V8 workload). p50/p99 are per measured tick; cold startup is a separate process probe.

| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | 27.688 | 32.669 | 35.67 | 121.30 | 408.00 | 0.02 | 51.95 | 700 | `1AE6DDAA3C17871D` |
| Aibou NativeAOT | 27.540 | 34.522 | 35.38 | 102.46 | 360.00 | 1.61 | 93.04 | 700 | `1AE6DDAA3C17871D` |
| Aibou csharpc (LLVM 20) | 14.805 | 20.516 | 64.18 | 67.85 | 240.00 | 2.69 | 73.08 | 700 | `1AE6DDAA3C17871D` |
| Raw C# csharpc (LLVM 20) | 14.369 | 20.320 | 67.15 | 49.31 | 96.00 | 0.45 | 64.78 | 680 | `1AE6DDAA3C17871D` |
| Rust DOD | 13.598 | 17.205 | 72.40 | 34.24 | n/a | 0.31 | 22.06 | 719 | `1AE6DDAA3C17871D` |
| Rust Bevy ECS | 15.725 | 22.811 | 60.81 | 56.86 | n/a | 1.02 | 19.58 | 1003 | `1AE6DDAA3C17871D` |

## Multi-core scorecard (`--threads 8`)

| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | 25.867 | 28.955 | 38.33 | 127.94 | 408.00 | 0.02 | 51.46 | 700 | `1AE6DDAA3C17871D` |
| Aibou NativeAOT | 26.122 | 30.316 | 37.78 | 103.00 | 360.00 | 1.61 | 25.22 | 700 | `1AE6DDAA3C17871D` |
| Aibou csharpc (LLVM 20) | 13.010 | 16.837 | 75.37 | 61.29 | 240.00 | 2.69 | 25.72 | 700 | `1AE6DDAA3C17871D` |
| Raw C# csharpc (LLVM 20) | 13.148 | 16.108 | 75.48 | 53.80 | 6219.60 | 0.45 | 25.20 | 680 | `1AE6DDAA3C17871D` |
| Rust DOD | 12.782 | 15.379 | 77.90 | 34.65 | n/a | 0.31 | 21.50 | 719 | `1AE6DDAA3C17871D` |
| Rust Bevy ECS | 14.488 | 21.219 | 67.39 | 57.76 | n/a | 1.02 | 19.19 | 1003 | `1AE6DDAA3C17871D` |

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