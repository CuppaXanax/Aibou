# Performance baseline and executable contracts

This document records the current non-browser performance baseline and the
commands used to reproduce it. Browser download, initialization and interactivity
are intentionally separate measurements; this suite does not start a browser.

## Reproducible CPU contract gate

Build and run the portable 12-workload profile from the repository root:

```powershell
dotnet build tests\Aibou.Benchmarks\Aibou.Benchmarks.csproj -c Release -m:2
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-contracts --samples 100 --warmup 10 --report artifacts\perf-contracts.json
```

In CI, archive `artifacts\perf-contracts.json` as a job artifact. A nonzero
process exit fails the gate. Use the same SDK, Release build, sample count and
runner class when comparing results. The workload inputs are fixed in
`PerformanceContractRunner`; samples are warmed before measurement. Timing is
reported as median (p50), p95, p99 and worst sample. Portable timing is
diagnostic, not a pass/fail threshold; managed-allocation contracts, streaming
state transitions and the retained-managed-memory bound are executable gates.
The working-set delta is recorded for diagnosis and is not treated as a stable
cross-runner limit.

The command runs these twelve non-browser workloads:

| # | Workload | Contract/evidence |
|---:|---|---|
| 1 | Scalar math kernel | Fixed arithmetic loop; latency percentiles |
| 2 | Vector transform kernel | 4,096 deterministic vectors; latency percentiles |
| 3 | Linear arena | 512 matrix allocations per reset; zero managed bytes/op |
| 4 | Unmanaged pool | Allocate/free roundtrip; zero managed bytes/op |
| 5 | 10k-entity world update | Dense velocity/transform iteration; zero managed bytes/op |
| 6 | Bare host tick | Empty compiled host pipeline; zero managed bytes/op |
| 7 | Eight-subsystem host tick | Compiled subsystem pipeline; zero managed bytes/op |
| 8 | Host startup | Build/start timing, cleanup outside the timed interval |
| 9 | Host teardown | Stop/dispose timing after a warmed host start |
| 10 | Streaming load/unload | Manifest JSON roundtrip plus a real in-memory level cell load and unload; final state asserted |
| 11 | Idle streamer scan | 128 unloaded cells; zero managed bytes/op |
| 12 | Resource create/dispose soak | Repeated world/arena creation and disposal; retained managed growth bounded |

Defaults are `--samples 100` and `--warmup 10`; both accept positive integer
overrides. `--report` accepts a path relative to the current directory or an
absolute path. `AIBOU_PERF_MAX_RETAINED_MANAGED_BYTES` sets the managed-growth
limit (default 33,554,432 bytes). The timing percentiles include runtime and
host scheduling noise, so compare them only on a stable, controlled machine.

### Initial local baseline

Captured with the command above on Windows 11 ARM64,
.NET SDK 11.0.101 / runtime 11.0.1, Release. Times are
milliseconds per sample; counts/allocations are the executable assertions.
This is a reproducibility reference, not a portable target:

| Workload | Alloc B/op | p50 | p95 | p99 | worst |
|---|---:|---:|---:|---:|---:|
| math.scalar | 0 | 0.0132 | 0.0156 | 0.0168 | 0.0169 |
| math.vector-transform | 0 | 0.0478 | 0.0669 | 0.1161 | 0.1190 |
| memory.linear-arena | 0 | 0.0001 | 0.0001 | 0.0002 | 0.0002 |
| memory.unmanaged-pool | 0 | 0.0001 | 0.0001 | 0.0001 | 0.0001 |
| world.10k-entity-update | 0 | 0.0340 | 0.0715 | 0.1235 | 0.3420 |
| host.bare-tick | 0 | 0.0002 | 0.0003 | 0.0003 | 0.0003 |
| host.8-subsystem-tick | 0 | 0.0003 | 0.0004 | 0.0004 | 0.0004 |
| host.startup | 7,224 | 0.0306 | 0.0353 | 0.0425 | 2.9024 |
| host.teardown | 0 | 0.0285 | 0.0345 | 0.0410 | 0.2681 |
| streaming.manifest-load-unload | 240,112 | 0.7313 | 0.9981 | 2.4519 | 3.5720 |
| streaming.idle-128-cells | 0 | 0.0033 | 0.0047 | 0.0049 | 0.0067 |
| resources.create-dispose-soak | 1,839,280 | 0.1502 | 0.3484 | 0.8836 | 1.4107 |

The 100-sample resource soak retained 144 managed bytes after full collections;
working set grew from 54,068 to 61,476 KiB and remains informational. The
host-startup worst sample (2.90 ms) and other timing outliers, especially
short sub-microsecond operations, should not be read as stable regressions from
one run.

The existing focused floor remains available:

```powershell
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-floor
```

It gates zero calling-thread allocations over 2,000 arena operations, 2,000
pool operations and 240 velocity updates over 100,000 entities. Its elapsed
time ceilings are conservative smoke limits, not performance regression
budgets.

## Twelve broader non-browser scenario entry points

For subsystem-specific coverage beyond the portable contract profile, the
benchmark executable exposes these fixed workload suites:

| Workload area | Invocation |
|---|---|
| Math kernels | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --math` |
| ECS scale | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --scale` |
| Physics | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --physics` |
| Network replication | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode` |
| Production networking / UDP | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode-prod` |
| Networking scale | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode-scale` |
| Mixed headless end-to-end | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --e2e` |
| VFX | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --vfx` |
| Drawing | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --drawing` |
| Scene stress | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --scene-suite` |
| Virtual geometry | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --vg-bench --ci` |
| GPU stress | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --gpu` |

All twelve are non-browser workloads. The virtual-geometry and GPU stress
profiles require a compatible graphics device/driver and should run only on a
designated hardware agent.
The GPU, windowed, shader, WebGPU and browser cold-start profiles are not
portable hosted-runner gates. Their executable modes are intentionally kept
separate from the headless CPU gate. On controlled hardware, archive raw output
alongside machine/driver identity and compare p50/p95/p99/worst rather than
turning one host's absolute frame time into a universal threshold.

## Baseline scope: startup, steady state, streaming and teardown

The portable profile measures:

* Host start and disposal independently, with host construction excluded from
  the teardown interval. Host build and start are included in startup; host
  setup is outside the teardown interval.
* Bare and composed steady-state host ticks after warmup.
* Streamed-cell transition cost including manifest encoding/decoding, level
  preparation/commit, and command-pumped unload. The gate asserts one cell is
  loaded and returns to `Unloaded`; the idle scan separately checks the
  no-transition allocation path.
* A repeated world/arena create-dispose soak, post-GC retained managed bytes,
  and process working set before/after. Native allocations and OS handles are
  not currently enumerated, and working set remains informational.

These are reproducible baseline workload timings, not cold process launch,
asset-import, GPU-residency, shader compilation, duplicate-import, full
streaming saturation, or real-device teardown measurements. Extend those with
the renderer/asset workload and a controlled hardware agent rather than
extrapolating from the portable profile.

## Story 10.2: measured library decision

`UploadQueryBenchmarks` verifies that all implementations produce the same
upload-byte total, then compares a span loop, LINQ and ZLinq at 32, 1,024 and
16,384 mesh records. The recorded Release baseline is:

| Meshes | Span loop | LINQ | ZLinq |
|---:|---:|---:|---:|
| 32 | 16.81 ns | 99.04 ns | 22.65 ns |
| 1,024 | 548.13 ns | 2,822.87 ns | 1,001.17 ns |
| 16,384 | 11,412.02 ns | 49,265.16 ns | 17,844.37 ns |

The span loop and ZLinq had no measured managed allocations; LINQ allocated
48, 48 and 50 bytes/op at these sizes. For this simple hot kernel, retain the
span loop: it is the fastest and allocation-free. ZLinq is a reasonable opt-in
where composed queries improve readability; this evidence does not justify
replacing LINQ or choosing a query library globally.

Reproduce the comparison with BenchmarkDotNet's in-process job:

```powershell
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --filter '*UploadQueryBenchmarks*' --inProcess --iterationTime 100 --iterationCount 5 --warmupCount 3
```

The run above used Windows ARM64 / .NET 11; remeasure on the target architecture
before treating timings as current. An earlier ADR-0012 run recorded different
absolute values, reinforcing that timing values are machine/run specific. The
upload-query comparison checks result equality before measurement and retains
the dataset sizes and benchmark methods as executable evidence.

## CI invocation

The bounded build and portable executable gate, suitable for a non-browser CI
job, are:

```powershell
dotnet build tests\Aibou.Benchmarks\Aibou.Benchmarks.csproj -c Release -m:2
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-contracts --samples 100 --warmup 10 --report artifacts\perf-contracts.json
```

The broader workload table is opt-in by agent capability and available CI time;
GPU/windowed workloads require controlled hardware. This change adds no CI
workflow or project plan edits.
