# Gameplay GC benchmark

How much work and managed allocation can a fixed-rate raid simulation sustain before it misses deadlines? This is a benchmark, not a recommendation to change the engine's collector. It includes no Unity measurements.

## Reproduce

Run from the repository root with .NET 11 and PowerShell 7.2+. Use Release builds outside the debugger. A short functional check is not a latency study:

```powershell
dotnet run -c Release --project tests\Aibou.Benchmarks -- --gameplay-gc --help
dotnet run -c Release --project tests\Aibou.Benchmarks -- --gameplay-gc --mode zlinq --frames 120 --warmup 30 --output artifacts\raid.json
.\scripts\gameplay-gc.ps1 -Trials 1 -Frames 120 -Warmup 30
```

The matrix publishes the small, engine-independent `Aibou.Benchmarks.GameplayGc` worker, then starts a new process per trial. It runs the same three modes on stock Workstation and Server GC. A single-core runtime that falls back to Workstation fails the Server check. Add `-NativeAot` for a stock NativeAOT executable (requires the platform toolchain). Add `-Satori` for the experimental **self-contained CoreCLR runtime** from the pinned `PublishWithSatoriGC` SDK, in Interactive and LowLatency modes. Neither option changes engine builds. The script verifies the published Satori CoreCLR against its NuGet runtime pack and checks the requested latency mode in the child. This compares runtime builds, **not just a switch on an otherwise identical runtime**. Record the pack version and binary hashes.

```powershell
# Five independent ten-minute trials per cell. Budget multiple hours.
.\scripts\gameplay-gc.ps1 -Trials 5 -Hz 60 -Frames 36000 -Warmup 600 -HeapMiB 1024 -Satori -NativeAot
# Quick pressure scan; narrow the range before doing the long runs.
.\scripts\gameplay-gc.ps1 -Trials 1 -Frames 3600 -ChurnKiB 0,16,64,256,1024,2048,5120,10240
# Compare against a matching run without the optional async combat feed.
.\scripts\gameplay-gc.ps1 -Scripts -Trials 1 -Frames 3600 -Satori
```

`-Satori` also adds stock Workstation LowLatency as a control. LowLatency can increase memory use; compare RSS and collection counts alongside deadlines. `trials.csv` records actual `IsServerGC` and latency readings. Satori can report `IsServerGC=true` even with `DOTNET_gcServer=0`; that flag does not identify the collector.

For 120 Hz double the frame counts to preserve duration. `-HeapMiB 64,256,1024,4096` sweeps retained payload sizes. Check available RAM before large runs; these numbers exclude array headers, the raid, harness, runtime and native memory. Sweep dimensions multiply, not add. `-Unpaced` measures throughput only. No missed-deadline count is reported in that mode. To rerun one configuration directly, invoke the published executable with the options in its JSON report, using `DOTNET_gcServer=1` for stock Server. Do not use `dotnet worker.dll` for a self-contained runtime comparison.

## Separate engine and library checks

```powershell
dotnet run -c Release --project tests\Aibou.Benchmarks -- --gameplay-gc --render --mode loop --frames 120 --warmup 30
dotnet run -c Release --project tests\Aibou.Benchmarks -- --filter '*GameplayQueryBenchmarks*' '*GameplayEventBenchmarks*'
```

`--render` uses the Windows D3D12 host and a 1280x720 offscreen scene, not the portable worker. Each tick sends health and positions through Aibou's in-process replication to a separate ECS world, verifies the replica, renders procedural actors from that replica and waits for GPU completion. It measures serialized end-to-end tick cost, including validation, **not** pipelined display FPS or WAN behavior. It rejects incomplete replicas and dropped draws. The matrix intentionally does not mix these results with simulation-only timings.

The BenchmarkDotNet checks isolate target selection (including captured vs static predicates) and R3 vs multicast delegate delivery. They are not part of the raid's timed workload or evidence for whole-game allocation rates.

## Method

- The default raid has 1,000 actors and **10,000 entity slots**, not 10,000 simultaneously active entities. It includes spatial targeting, projectiles, effects, hazards, party threat, loot and a ranked combat log, with bursts every 15 simulation seconds and a death/respawn wave every 60. The modes are different implementations of the same rules: LINQ groups parties and materializes lists, ZLinq uses contiguous party slices and scratch storage, and the loop uses hand-written reductions. **Compare runtimes within a mode.** Differences between modes include algorithm and storage choices, not just library overhead. Use the matched target queries above for the narrower library comparison.
- `-Scripts` (`--scripts` in the worker) adds the same async combat feed to each mode. It aggregates combat events by target and kind in a dictionary, resumes on the next simulation tick on the same thread, formats messages into a list, hashes them and retains the last 512 lines. The last tick's pending batch is not drained. This measures tick-driven continuations, not thread-pool or network latency. `ScriptBytesPerTick` is separate from `RaidBytesPerTick`; add them for total gameplay bytes on the tick thread.
- Same seed, actor count, entity count, rate, warmup and measured tick count in every cell. Warmup advances the world; measured sample `i` is simulation tick `warmup + i`. No forced collections or no-GC regions. Every timed digest and the final state are checked against a fresh loop replay **after** sampling, before writing a result. The matrix also compares end fingerprints across processes. These checks catch divergence, not bugs common to all implementations.
- The retained graph contains linked nodes with initialized 8 KiB payloads and changing references. `--churn-kib` adds a separate stream of short-lived arrays of at most 8 KiB each. Up to 64 graph slots retain the last block from recent ticks. This is synthetic small-object pressure, not a claim about typical games or large-object allocations. Zero churn does **not** imply zero gameplay allocations. Compare identical gameplay at zero added pressure before varying churn.
- The worker uses a single monotonic origin. Tick `i` is due to start at `i / hz` seconds and finish by `(i + 1) / hz`. A late tick does not reset the schedule or skip simulation. A long pause can therefore cause multiple misses. Sleep followed by spinning trades CPU for precision; the CPU figure includes pacing and background runtime work. OS wakeup delays count against scheduled completion.
- **Work** spans the raid, optional pressure, optional host and allocation counters. **Scheduled completion** includes start delay and backlog. The raw CSV timestamps are relative stopwatch ticks; use `StopwatchHz` in the JSON. Percentiles use nearest rank per process. `pauseDelta100ns` is the change in the runtime's cumulative pause counter between samples, including the interval between ticks, not the duration of an individual GC or proof a miss was GC-induced.
- Bytes by stage are managed allocations on the tick thread. `ProcessAllocatedBytes` also includes other managed threads and instrumentation. CPU seconds and collection counts are process deltas. RSS snapshots bracket the run; peak RSS is the process high-water mark through sampling, including initialization and warmup. Output, sorting and reference replay are outside these measurements.

## Interpretation

Each matrix directory contains build identity and order seed (`manifest.json`), one row per completed trial (`trials.csv`), per-run JSON plus `.ticks.csv`, and a `summary.csv` written only after all trials succeed. Never pool unpaced and paced runs, or rendered and simulation-only runs. Discard incomplete matrices. Report every trial, median and range across fresh processes, absolute misses and denominator, longest streak, worst tick, CPU, memory and allocation cost. A 120-frame p99.9 is just the maximum.

For a publishable run, record hardware, OS, power mode, thermals, CPU limits, runtime, GC settings and commit. Use an idle machine and fixed power policy. Define an acceptable miss rate and memory ceiling **before** inspecting results. Report the highest tested load meeting both in every replicate, not an extrapolated universal allocation budget. Recheck borderline cases and run hour-long soaks on finalists. No observed misses is not a guarantee. For a future Unity comparison, preserve the portable workload, seeds, checksums and time accounting; compare release players, not the editor.
