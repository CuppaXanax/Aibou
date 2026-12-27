# Performance baseline and executable contracts

This document records the current non-browser performance baseline and the
commands used to reproduce it. Browser download, initialization and interactivity
are intentionally separate measurements; this suite does not start a browser.

## 2026-12-26 hardware check

Windows ARM64, D3D12, .NET 11.0.1,
Release. The first column uses renderer `c1718195` plus repaired benchmark
bindings; the repeat uses the `8d6cd7d5` renderer generation. The new hybrid
lighting modes are opt-in and were **not** used in Fleet or mixed E2E.
GPU workloads ran serially, but some CPU profiles overlapped the repeat.
These are screening measurements, not a controlled attribution to one commit.

| Workload | First FPS | Repeat FPS | Repeat GPU mean (ms) | Repeat process B/60 frames |
|---|---:|---:|---:|---:|
| Fleet ECS indirect 50k | 260 | 258 | 3.87 | 0 |
| Fleet ECS indirect 200k | 127 | 125 | 8.03 | 0 |
| Fleet GPU resident 50k | 258 | 251 | 3.98 | 0 |
| Fleet GPU resident 200k | 128 | 124 | 8.09 | 0 |
| Mixed 1080p | 193 | 212 | 4.70 | 504 |
| Mixed 4K | 112 | 113 | 8.81 | 0 |

Fleet used all four GLBs, 35 warmup and 60 measured frames, with no dropped
draws. GPU-resident throughput was below earlier observations of 301-302
and 135-136 FPS **before and after** the hybrid changes. Mixed E2E used 20
warmup and 60 measured frames; both resolutions passed readback. Repeat
host p99 was 8.63/11.21 ms. Mixed now averages the GPU samples instead of
reporting the last sample. Fleet estimates throughput from the slower of
CPU work and GPU time; mixed includes CPU waits. Neither is synchronized
path-tracing latency.

The 12 portable contracts (100 samples, 10 warmup), performance floor and
seven Epic 12 profiles (30 samples, 10 warmup, 10 disposal iterations) passed.
The 10k moving + 5 animated VRM + 128 static frame stage measured
1.588/2.611/2.738 ms p50/p95/p99 with 0 process B/op. All seven 720p scenes
reported 0 B/60 frames and no drops. At 1080p the 1,000-character crowd
reported 29 FPS, 0 B/60 frames and no drops after sizing the bone arena;
the previous 30 FPS result omitted 2,475 skinned draws. The 100-player arena
and 1,000-player shard reached 77.5 and 74.3 FPS. The repaired 1M-particle
VFX dispatch averaged 2.240 ms over 60 GPU samples.

### Recovery measurements on the same device

Three subsequent Release sweeps used occupied-bucket culling, class/depth
grouping, compact indexed proxy geometry and a fast path for default SDR.
All seven visible LOD-count rows matched the original culler in each sweep.
Both GPU-resident tiers below reported zero drops and 0 B/60 frames.

| Fleet GPU resident | FPS by sweep | Median FPS | Median GPU mean (ms) |
|---|---|---:|---:|
| 50k | 311, 309, 313 | 311 | 3.22 |
| 200k | 177, 175, 171 | 175 | 5.70 |

The initial 256/512 clustered runs took 59.30/117.97 ms versus
269.97/549.60 ms brute force, and the 1,024-light run stalled. Rejecting
out-of-range lights before full shading let both paths finish:

| Local lights | Clustered GPU mean (ms) | Brute-force GPU mean (ms) |
|---:|---:|---:|
| 256 | 42.29 | 146.23 |
| 512 | 76.22 | 273.17 |
| 1,024 | 140.32 | 521.67 |

The legacy clustered shader at `e6047f4d` stopped after 128 matches per
cluster. Its 11.72/20.21/25.88 ms measurements are historical references,
not equivalent work when a cluster contains more than 128 lights. Compare
against the full brute-force image before accepting a faster implementation.

### Renderer and replication recovery (AC, D3D12 Release)

Same device, full anime stack. The built-in vertex factory again batches
skinned/morphed instances and skips unused bone reads. Custom vertex
factories and pre-skinned draws retain their separate paths. No dropped
draws or managed allocations were recorded for these tiers.

| Animated VRMs at 1080p | Before FPS | After FPS (two runs) | Draws before / after |
|---:|---:|---:|---:|
| 100 | 84 | 133 / 132 | 3,697 / 317 |
| 250 | 61 | 112 / 113 | 8,396 / 464 |
| 500 | 45 | 87 / 88 | 15,632 / 756 |
| 1,000 | 31 | 64 / 64 | 28,542 / 912 |

The clustered sweep measured 17.97/27.37/45.05 ms GPU mean at 256/512/1,024
lights, versus 46.27/82.62/144.74 ms before point-light specialization.
The corresponding brute-force means were 45.80/78.73/139.13 ms.
The 1,024-light PBR and toon image tests compare the optimized clustered
path with full, linked brute-force evaluation, allowing one 8-bit step.

The seven 720p scenes recorded no drops or managed allocations. Battle
rose from 32.5 to 58.7/59.1 FPS with 1,000/1,000 palettes. Skyline rose from
66.5 to 72.9/78.9 FPS. Reusing bounds across passes and checking the previous
ordering reduced CPU time from 14.04 to 11.38/9.69 ms. GPU time averaged
13.43/12.56 ms, with 7.45 ms in main geometry on the first sampled frame.

For BR Island (50k entities), three runs each before and after moving
poll cadence checks outside the component-store loop gave median isolated
polls of 0.161 and 0.125 ms. The latter three runs averaged 3.559, 3.551
and 3.772 ms per server tick, with no missed deadlines. This is still
above the historical 3.16 ms. A final repeat reached 3.189 ms and 150.6
client FPS. All seven HUD runs reported 0 B over 60 frames after switching
numeric formatting to constrained span writes.

The standalone GPU-driven
stress shader's Hi-Z entry is empty, so those rows measure extra dispatch
overhead, not occlusion culling.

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

| Workload | Calling-thread B/op | Process-wide B/op | p50 ms | p95 ms | p99 ms | worst ms |
|---|---:|---:|---:|---:|---:|---:|
| math.scalar | 0 | 0 | 0.0113 | 0.0132 | 0.0208 | 0.0314 |
| math.vector-transform | 0 | 0 | 0.0304 | 0.0326 | 0.0370 | 0.0425 |
| memory.linear-arena | 0 | 0 | 0.0000 | 0.0001 | 0.0001 | 0.0001 |
| memory.unmanaged-pool | 0 | 0 | 0.0001 | 0.0001 | 0.0001 | 0.0002 |
| world.10k-entity-update | 0 | 0 | 0.0172 | 0.0187 | 0.0199 | 0.0204 |
| host.bare-tick | 0 | 0 | 0.0001 | 0.0002 | 0.0002 | 0.0002 |
| host.8-subsystem-tick | 0 | 0 | 0.0002 | 0.0003 | 0.0003 | 0.0003 |
| host.startup | 7,224 | 7,224 | 0.0221 | 0.0299 | 0.0408 | 0.1438 |
| host.teardown | 0 | 0 | 0.0243 | 0.0623 | 0.0710 | 0.0925 |
| streaming.manifest-load-unload | 240,100.8 | 240,110.4 | 0.5456 | 0.8565 | 1.1210 | 1.6693 |
| streaming.idle-128-cells | 0 | 0 | 0.0028 | 0.0039 | 0.0041 | 0.0047 |
| resources.create-dispose-soak | 1,839,280 | 1,839,280 | 0.0797 | 0.1351 | 0.4760 | 0.5456 |

The 100-sample resource soak retained 2,096 managed bytes after full
collections. Private bytes changed from 29,655,040 to 37,249,024, working set
from 59,883,520 to 67,596,288, and handles/threads stayed at 253/11; these OS
measurements are informational. The latest run's timing outliers, especially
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

## Broader non-browser scenario entry points

For subsystem-specific coverage beyond the portable contract profile, the
benchmark executable exposes these fixed workload suites:

| Workload area | Invocation |
|---|---|
| Math kernels | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --math` |
| Persistent job graph vs parallel-for | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --filter "*JobGraphBenchmarks*"` |
| ECS scale | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --scale` |
| ECS phase scheduling | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --world-phase` compares serial and scheduled execution of two independent chains with opposing substep costs. Reports p50/p95/p99 and process-wide managed allocation after warmup, and checks every final position and velocity against serial execution. |
| Physics | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --physics` |
| Network replication | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode` |
| Production networking / UDP | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode-prod` |
| 100-player MMO arena (Windows D3D12, 1080p) | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --mmo-arena` (optional `--capture arena.png` after measurement) |
| Live MMO arena | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --mmo-arena-window` (WASD, Shift dash, Space fire, drag orbit, wheel zoom, F follow, Esc exit) |
| MMO shard (Windows D3D12, 1080p) | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --mmo-shard 1000` (optional `--capture shard.png`) |
| Live MMO shard | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --mmo-shard-window 1000` (same controls as the arena) |
| 50,000-actor island (Windows D3D12, 1080p) | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --br-50k` (optional `--60hz` and `--capture island.png`) |
| Live 50,000-actor island | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --br-50k-window` (optional `--60hz`, same controls as the arena) |
| Networking scale | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --netcode-scale` |
| Mixed headless end-to-end | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --e2e` |
| Real-asset 1080p fleet (CPU, ECS indirect, GPU resident) | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --eve-fleet` |
| GPU indirect frustum culling | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --gpu-driven` |
| Seven offscreen scenes with pass timings | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --scene-suite --passes` |
| VFX | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --vfx` |
| Drawing | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --drawing` |
| UI typography raster | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --typography` uses the installed-font catalog (or `AIBOU_TEST_FONT_PATH`), shapes with FreeType + HarfBuzz, warms the UI glyph cache, then measures cached raster draws for content and spaces. A Windows/.NET 11.0.1 run with Arial measured 23,791 iterations/s and 0 B allocated across 10,000 iterations; throughput is observational, not a threshold. |
| Scene stress | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --scene-suite` |
| Virtual geometry | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --vg-bench --ci` |
| GPU stress | `dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --gpu` |

The MMO arena uses 101 OS UDP sockets on IPv4 loopback with 100 authenticated
ChaCha20-Poly1305 sessions. A 60 Hz authority sends 20 Hz quantized snapshots
and a 10 Hz coarse player feed for distant avatars and radar. Aibou's link
conditioner runs **after** socket receive and authentication (25 ms per
direction, ±10 ms jitter and 2% loss). Cyan blips are
in the client's replicated set, gray blips are radar-only and orange dots
are projectiles. The headless mode warms up for 150 frames, then measures
60 frames including the HUD. FPS includes the GPU drain; client CPU excludes
server, bots and fence waits. The table and HUD report bidirectional KB/s per
client per simulated second for inputs, ACKs, snapshots and radar, including
the 18-byte Aibou header and 16-byte authentication tag. Payload-only and
estimated UDP/IPv4 (+28 bytes per datagram) rates are also printed, along
with sent and authenticated data counts. Handshakes precede measurement.
Lost counts all conditioner drops; recovered
counts missing input datagrams restored before consumption via redundancy,
not snapshot retries. Error compares prediction to the received pose at the
same tick before reconciliation. Allocation is process-wide managed bytes.

Both shard commands accept an optional count (default 1,000; range 1–2,048).
Each player has a UDP socket, encrypted connection and client ECS replica. At
the default size the 1.6 km square shard contains 1,000 players, 2,000 shot
slots, 1,000 crystals and 1,000 drones. The central battle has 100 players;
36 satellite battles have 25 each. The 30 Hz server sends 10 Hz spatial
snapshots (26 m radius, up to five packets per update). Only Client #0
subscribes to the separate 2 Hz coarse world radar. The radar magnifies the
local AoI 10×; remote dots never create 3D avatars. The HUD includes radar
in Client #0's bandwidth, distinguished from the all-client mean and total.

Headless shard runs warm up for 180 rendered frames (including two bulk AoI
transitions to grow deferred despawn queues), then measure 60 frames at a
simulated 1/60 s per frame (30 server ticks). FPS is measured wall-clock
throughput, not a forced 60 FPS. The live window uses elapsed time instead.
Both modes interpolate between predicted local ticks and sample buffered
remote snapshots. Conditioner delays are checked on simulation ticks, so
50 ms is the configured network RTT, not measured application latency.
Server and parallel bot wall times are per tick; client CPU and GPU times are
per rendered frame. Peak server tick and overrun count expose snapshot spikes
that the average percentage of the 33.33 ms budget would otherwise hide.

The island uses the arena's 101 encrypted UDP endpoints and link settings.
It runs **both** the authority and spatial delta replication at 30 Hz
(`--60hz` doubles both), with 180 warmup and 60 measured render frames.
Ten fights share a 1.6 km square world. The server tracks 100 players,
200 projectiles, 300 floating supplies, 400 drones and 49,000 destructible
props. Client #0 renders only the 42 m AoI from its own decoded ECS replica.
Its 2 Hz world radar is separate. Reported actor counts are live ECS/network
bindings, not reserved capacity or unacknowledged destroy records.

Dormancy uses `SetPollFrequency(int.MaxValue)` after the initial poll. A
scripted damage workload wakes 64 props per tick (48 around fights and 16
across the island). Surviving health changes replicate; depleted props stop
replicating, despawn and are rebuilt with new ECS and network identities.
The props return to sleep after the flush. The benchmark checks the sleep
settings and spatial membership, Client #0's received health changes and
destroy ACKs (which also include AoI exits). This tests replication load,
not projectile collision, building physics or parity with a particular game.

`ReplicationManager.PollWorld` still scans all registered actors for liveness
and checks poll intervals in `NetComponentStore.PollRange` and the frequency
bookkeeping pass. Sleeping skips component reads and quantization, not those
linear scans. The timed `FlushTick` includes polling, packet preparation and
UDP sends. The separate unchanged-world poll probe runs after timing and
does not estimate the entire cost of a changing world.

All are non-browser workloads. The virtual-geometry and GPU stress
profiles require a compatible graphics device/driver and should run only on a
designated hardware agent.
The GPU, windowed, shader, WebGPU and browser cold-start profiles are not
portable hosted-runner gates. Their executable modes are intentionally kept
separate from the headless CPU gate. On controlled hardware, archive raw output
alongside machine/driver identity and compare p50/p95/p99/worst rather than
turning one host's absolute frame time into a universal threshold.

## Epic 12 actual-engine profiles

The opt-in `--perf-epic12` command runs bounded, named engine scenarios. The
portable `--perf-contracts` command remains unchanged. Graphics profiles use
headless D3D12 and a generated in-memory asset, not a mock renderer; select WARP
with `AIBOU_PERF_WARP=1` where a hardware adapter is unavailable. No elapsed
time, private-byte, working-set, handle or thread-growth value is a pass/fail
budget. The profiles fail only if their workload's required asset, transition,
animation binding or sprite draw does not occur. The `workers` profile also
checks exact range coverage and that the explicitly tracked unmanaged arena is
released after every disposal cycle.

| `--only` name | Actual path and fixed scope |
|---|---|
| `sprites` | D3D12 `SpriteRenderer2D` world system → `SpriteBatch` / render-graph pass; 512 sprites, generated PNG, cold/warm/reload through `ContentManager` |
| `static3d` | Generated PBR GLB through `ContentManager` → 128 `RenderModelData` instances → standard 3D world-rendering and D3D12 passes; cold/warm/reload |
| `vrm` | Generated VRM 1.0 humanoid through `VrmAssetImporter` → five bound animation instances → skinned standard renderer; cold/warm/reload |
| `physics` | Existing Jolt runner: 1,000-crate tower, 65k-triangle terrain + 400 rocks, 30 ragdolls, and 15 soft-body cloths |
| `networking` | Existing production networking runner: 16 bot clients over loopback UDP + AEAD, authoritative arena simulation |
| `game` | Mixed 10k moving ECS entities + five animated VRMs + 128 static PBR props in the real host, animation, world-rendering and D3D12 paths; 320×180 |
| `workers` | Repeated real host start/tick/disposal with the engine `JobScheduler`, 16,384-item parallel range dispatch and a tracked native `LinearArena`; separates first-dispatch and warmed per-worker allocation |

`cold` means the first content-cache miss within that newly built profile host,
not a cold operating-system process or cold JIT. `warm` verifies repeated loads
return the same cached handle. `reload` calls `ContentManager.ReloadFromBytesAsync`
and commits reloads before rendered frames. Asset/frame stages report p50, p95,
p99 and worst sample, without timing thresholds.

Example designated-agent invocations:

```powershell
$env:AIBOU_PERF_WARP = '1'
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-epic12 --only sprites,static3d,vrm --samples 30 --warmup 10 --report artifacts\epic12-rendering.json
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-epic12 --only physics,networking --network-seconds 5 --report artifacts\epic12-simulation.json
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-epic12 --only game --samples 30 --warmup 10 --report artifacts\epic12-game.json
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-epic12 --only workers --disposal-iterations 10 --report artifacts\epic12-workers.json
```

Without `--only`, all seven profiles run. `--network-seconds` controls the UDP
soak; `--samples` and `--warmup` apply to asset-cache and frame stages.
`--disposal-iterations` controls the measured host/scheduler/arena create-use-
dispose cycles (default 10); one unreported warmup cycle precedes them. The
worker profile records `JobScheduler.LastDispatchMainThreadAllocatedBytes` and
`LastDispatchWorkerAllocatedBytes` for each scheduler's first and warmed
dispatch. Its `MemoryBudgetTracker` reports the explicit probe arena's exact
native peak/current bytes; process private bytes, working set, handles and
threads remain whole-process growth proxies, not native-only counters.

Every profile and measured stage reports calling-thread managed bytes and
process-wide managed bytes (`GC.GetTotalAllocatedBytes(precise: true)`)
separately. Before/after samples include managed heap, GC committed bytes,
process private bytes, working set, OS handles and thread count. Private bytes
and working set are OS-level growth proxies that include more than native
allocations; the runtime does not expose a portable exact native-allocation
counter. A post-run full-GC pair helps distinguish retained managed heap from
process-resident growth. These are point samples, not peak tracking.

### Initial local actual-engine evidence

Captured on Windows 11 ARM64 / .NET 11.0.1 with D3D12 WARP.
Graphics profiles used three samples and one warmup, except `game` (five and
two). Physics and networking ran as separate profiles; the network run used a
2-second soak. Measurements are illustrative and machine/driver specific:

| Profile | Total elapsed ms | Process managed B | Private Δ B | Working-set Δ B | Handles Δ | Threads Δ |
|---|---:|---:|---:|---:|---:|---:|
| sprites.2d-system+batch+rhi | 3,562 | 1,493,072 | 27,201,536 | 36,974,592 | +87 | +4 |
| static3d.pbr-glb+world-rendering | 2,632 | 33,449,328 | 172,584,960 | 98,209,792 | +91 | +7 |
| vrm.import+animation+skinned-render | 1,563 | 363,105,416 | 527,659,008 | 447,733,760 | +90 | +12 |
| physics.jolt-four-scenarios | 5,044 | 6,475,216 | 9,756,672 | 18,919,424 | +58 | 0 |
| networking.udp-aead-16-client-arena | 3,247 | 27,766,824 | 40,337,408 | 34,201,600 | +56 | 0 |
| game.mixed-10k-movement+5-vrm+128-static-pbr | 2,125 | 379,779,976 | 531,300,352 | 457,773,056 | +90 | +12 |

WARP private-memory growth is expected for this graphics backend and is not a
budget. In the 5-sample representative-game run, frame p50 was 108.27 ms and
p99 273.76 ms; reload, shader upload and adapter behavior are included only in
the specifically named setup/reload stages, not those steady frame samples.

### Worker allocation and repeated-disposal evidence

The focused `workers` profile was run on Windows ARM64 with .NET
11.0.1 using this command:

```powershell
dotnet run -c Release --no-build --project tests\Aibou.Benchmarks -- --perf-epic12 --only workers --disposal-iterations 5 --report artifacts\epic12-workers.json
```

Each measured cycle completed all 1,024 dispatched ranges and reported an
exact 65,536-byte `LinearArena` native peak with 0 tracked bytes remaining
after disposal. The first dispatch on each newly started worker pool reported
128 worker-thread managed bytes (0 on the main thread); the warmed dispatch
reported 0 worker and 0 main-thread bytes. Each cycle allocated 171,008
process-wide managed bytes for host/scheduler/arena startup and teardown. Cycle
elapsed time ranged from 1.290 to 1.778 ms; these numbers are diagnostic only.

| Cycle | First worker B | Warm worker B | Native peak/remaining B | Private Δ B | Handles Δ | Threads Δ |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 128 | 0 | 65,536 / 0 | -503,808 | +8 | 0 |
| 2 | 128 | 0 | 65,536 / 0 | +282,624 | 0 | 0 |
| 3 | 128 | 0 | 65,536 / 0 | +4,096 | 0 | 0 |
| 4 | 128 | 0 | 65,536 / 0 | 0 | 0 | 0 |
| 5 | 128 | 0 | 65,536 / 0 | 0 | 0 | 0 |

Across the enclosing worker profile, private bytes increased 372,736 B and
working set increased 2,793,472 B; handles increased 16 and threads were
unchanged. A full-GC pair at the end had identical private bytes
(10,125,312 B before and after), with 8 threads both before and after; handles
went from 238 to 230. OS snapshots vary with runtime/allocator activity and
are evidence, not an assertion that all native allocations are attributable
or leak-free. The exact probe-arena tracker and the worker-thread managed-byte
counters provide the attributable measurements.

Focused scheduler regressions:

```powershell
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj -c Release --filter FullyQualifiedName~JobScheduler
```

The run passed 8 scheduler tests, including per-thread allocation attribution
and repeated scheduler/arena disposal.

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
  and process private bytes, working set, handles and threads before/after.
  These OS snapshots remain informational; no exact native-only allocation
  counter is available.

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

Scheduled and manual framework runs require all twelve portable workloads
and archive the JSON report. The broader profiles are opt-in; use a controlled
adapter and runner for GPU timing comparisons.
