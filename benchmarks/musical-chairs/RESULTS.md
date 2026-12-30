# Hawthorne Memorial Institute for Applied Musical Chairs

> Generated 2026-12-30 05:22:37 -08:00 on Windows ARM64. Power: Windows BatteryStatus.PowerOnline=True. Contenders ran serially.

Workload: 100,000 participants, 100,000 chairs, SplitMix64 seed `0x484D494D43483101`, 20 warmup ticks and 120 measured ticks/revision. Timings include a per-tick FNV-1a digest. See [SPEC.md](SPEC.md) for the shared rules and [run-matrix.ps1](run-matrix.ps1) for the build/run procedure.

Compared: Aibou CoreCLR, Aibou NativeAOT, Rust DOD, Rust Bevy ECS, C# csharpc (LLVM 20).

## V8 scorecard

Each row is V8 (the complete V1–V8 feature set); p50/p99 are per measured tick. Cold startup is a separate process invocation of the startup probe. Binary size is the main executable/module only, not a complete framework deployment.

| Contender | p50 tick (ms) | p99 tick (ms) | Throughput (ticks/s) | Peak RSS (MB) | Managed alloc/tick (B) | Binary (MB) | Cold startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | 25.795 | 29.692 | 38.69 | 106.02 | 0.00 | 0.01 | 80.85 | 567 | `1AE6DDAA3C17871D` |
| Aibou NativeAOT | 25.468 | 30.380 | 38.85 | 86.13 | 0.00 | 1.60 | 85.35 | 567 | `1AE6DDAA3C17871D` |
| Rust DOD | 11.647 | 13.912 | 84.50 | 23.36 | n/a | 0.18 | 18.92 | 514 | `1AE6DDAA3C17871D` |
| Rust Bevy ECS | 12.781 | 15.335 | 77.01 | 46.62 | n/a | 0.78 | 18.48 | 771 | `1AE6DDAA3C17871D` |
| C# csharpc (LLVM 20) | 11.803 | 15.405 | 81.63 | 48.15 | n/a | 0.40 | 44.12 | 541 | `1AE6DDAA3C17871D` |

## Cross-contender digest parity

Every measured revision digest matched across all contenders. V8 rollback also matched the forward/replayed digest on each contender.

| Revision | Final FNV-1a digest |
|---:|---|
| V1 | `5DDF00057C6E9F02` |
| V2 | `1FC34DFD737DB437` |
| V3 | `96F9C69BB9B8F8E1` |
| V4 | `558384E9CD2B27EE` |
| V5 | `DEF04F4692893444` |
| V6 | `FB8045512357077B` |
| V7 | `D68DC125CB29FE02` |
| V8 | `1AE6DDAA3C17871D` |

Aibou CoreCLR was run in Release with `DOTNET_TieredPGO=1`; NativeAOT used `dotnet publish -c Release -r win-arm64 -p:PublishAot=true`. Rust builds used `--release`.

Lines of gameplay code exclude blank and comment-only lines. For Bevy, LOC includes its entrypoint and the shared simulation kernel.