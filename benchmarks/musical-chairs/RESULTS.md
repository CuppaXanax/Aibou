# Hawthorne Memorial Institute for Applied Musical Chairs

> Timing scorecards were **not run** for this update: Windows reported
> `BatteryStatus.PowerOnline=False`, so the required verified-AC gate prevented
> benchmarking. No prior timings are carried forward as if they were measured
> for this matrix. Run `.\run-matrix.ps1` while AC power is verified to produce
> both tables.

Workload and digest contract: 100,000 participants/chairs, SplitMix64 seed
`0x484D494D43483101`, 20 warmup plus 120 measured ticks for each V1–V8 revision.
The runner executes contender batches serially for both `--threads 1` and
`--threads 8`, validates every canonical digest and V8 replay, then writes the
two scorecards here.

## Single-thread scorecard (`--threads 1`)

| Contender | p50 (ms) | p99 (ms) | Ticks/s | Peak RSS (MB) | Alloc/tick (B) | Binary (MB) | Startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | Not run | — | — | — | — | — | — | — | — |
| Aibou NativeAOT | Not run | — | — | — | — | — | — | — | — |
| Aibou csharpc (LLVM 20) | Not run | — | — | — | — | — | — | — | — |
| Raw C# csharpc (LLVM 20) | Not run | — | — | — | — | — | — | — | — |
| Rust DOD | Not run | — | — | — | — | — | — | — | — |
| Rust Bevy ECS | Not run | — | — | — | — | — | — | — | — |

## Multi-core scorecard (`--threads 8`)

| Contender | p50 (ms) | p99 (ms) | Ticks/s | Peak RSS (MB) | Alloc/tick (B) | Binary (MB) | Startup (ms) | Gameplay LOC | V8 digest |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Aibou CoreCLR | Not run | — | — | — | — | — | — | — | — |
| Aibou NativeAOT | Not run | — | — | — | — | — | — | — | — |
| Aibou csharpc (LLVM 20) | Not run | — | — | — | — | — | — | — | — |
| Raw C# csharpc (LLVM 20) | Not run | — | — | — | — | — | — | — | — |
| Rust DOD | Not run | — | — | — | — | — | — | — | — |
| Rust Bevy ECS | Not run | — | — | — | — | — | — | — | — |

## Canonical digest targets

These are the expected values enforced by `run-matrix.ps1`, not results from
this AC-blocked run.

| Revision | Expected FNV-1a |
|---:|---|
| V1 | `5DDF00057C6E9F02` |
| V2 | `1FC34DFD737DB437` |
| V3 | `96F9C69BB9B8F8E1` |
| V4 | `558384E9CD2B27EE` |
| V5 | `DEF04F4692893444` |
| V6 | `FB8045512357077B` |
| V7 | `D68DC125CB29FE02` |
| V8 | `1AE6DDAA3C17871D` |

## Aibou csharpc status

**Compiled successfully.** `dotnet build` produced the real
`csharp-aibou\bin\Release\net11.0\MusicalChairs.Aibou.dll`, referencing both
`Aibou.Core` and `Aibou.World`; csharpc `-O2` compiled that DLL into
`csharpc\bin\MusicalChairs.Aibou.Native.exe`. Its `--startup-probe` returned
`STARTUP_OK`. The csharpc front-end emitted warning `CSLLVM0006` (limited
stack-trace frames for its implemented BCL members), and no `CSLLVM0001`
diagnostic.

The separate standalone `Raw C# csharpc (LLVM 20)` source control also compiled
and passed its startup probe. All six contender startup probes were exercised.
Full cross-contender digest verification and timing measurements remain gated
on the AC-powered matrix run.
