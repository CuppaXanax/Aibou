# Hawthorne Memorial Institute benchmark contract

Each contender simulates 100,000 participants and 100,000 chairs at both
`--threads 1` and `--threads 8`.
All state uses signed 32-bit integer coordinates in `[0,4095]`; there is no
floating-point gameplay. The fixed seed is `0x484D494D43483101`. Initialization
uses SplitMix64 (the standard increment, xor-shift, and multiply constants),
chairs first and participants second, in ascending ID order. A participant's
partner is `id ^ 1`; an unmatched final participant would partner with itself.

Each contender runs revisions V1 through V8 independently. Each revision gets
20 warmup ticks and 120 measured ticks. A round clears chair occupancy every
32 ticks; every 64 ticks also exorcises ghosts. All decision loops use ascending
participant IDs, then chair IDs, so collision and tie resolution is stable.
Participants move by velocity times speed and bounce at the arena boundary;
V4 additionally moves the chairs by their velocities and bounces them.

* **V1:** searching participants try two deterministic candidate chairs. An
  empty active chair seats the first contender; collisions continue searching.
* **V2:** an available chair is reserved for one participant and claimed on
  the next tick. Invalid or expired reservations are released; round resets
  clear all reservations.
* **V3:** pairs score candidate chairs for adjacency and physical proximity.
  A loyal lower-ID partner may release a non-adjacent seat and re-seat nearby.
* **V4:** moving chairs update before participant decisions.
* **V5:** a participant may steal an occupied candidate only when strictly
  bolder than its occupant; the ejected participant returns to Searching.
* **V6:** unseated participants become Ghosts at each 32-tick round boundary.
  Ghosts deterministically haunt a chair; less-bold living participants avoid
  a haunted chair.
* **V7:** ghosts periodically possess a deterministic living target. Possession
  temporarily releases its seat, overrides its state/target, and ends by
  timeout or the 64-tick round reset.
* **V8:** in addition to V1–V7, the full mutable state and RNG state are
  snapshotted at the end of the measured window. Twelve ticks are advanced,
  restored, replayed, and required to produce the same digest.

After every measured tick, the program computes 64-bit FNV-1a. The hash starts
at `14695981039346656037`, uses prime `1099511628211`, and appends little-endian
bytes for revision, tick, RNG state, then all participant fields in this order:
`x,y,vx,vy,speed,boldness,loyalty,preferred,partner,state,target,
possess_until,possessed_by`; chair fields follow in this order:
`x,y,vx,vy,occupant,reserved_by,haunted_by,active,reserve_until`.
The runner checks every revision's final measured digest across contenders and
both thread counts, and checks V8 replay digests independently.

Disjoint chair movement, per-participant movement and candidate-score
preparation, and ghost intent calculation run in parallel ranges. Participant
seating, reservation, steal, haunt-claim, and possession conflict resolution
stay in ascending-ID order. Movement preparation records possible moves for
all participants and commits each only when its deterministic decision step
runs; score preparation is reused only while its partner-seat snapshot is still
current. This preserves the case where an earlier participant ejects or seats
a later participant.

The DOD Rust executable is SoA and uses a Rayon pool with the requested thread
count. Bevy stores the same full participant/chair state in ECS components,
extracts it into the shared SoA tick kernel, then applies it through parallel
ECS queries on a configured Bevy task pool; the kernel's independent ranges
use a same-sized Rayon pool. Aibou advances `FrameScheduler`, uses
`JobScheduler(workers)` and a reusable `JobGraph` for tick preparation, and
dispatches independent ranges with `DispatchParallelFor`; its `EntityWorld`
owns participant lifetimes.

Timings include the post-tick digest. The PowerShell runner executes contenders
serially at each thread count, verifies Windows reports
`BatteryStatus.PowerOnline=True`, and writes both scorecards and all-revision
digest parity to `RESULTS.md`. Binary size is
the main executable/module (not shared framework/runtime files); cold startup
is a separate `--startup-probe` process launch. LOC excludes blank and
comment-only lines.

From this directory, `dotnet run --project .\csharp-aibou\MusicalChairs.Aibou.csproj -c Release -- --threads 8`
runs Aibou on CoreCLR. `dotnet publish .\csharp-aibou\MusicalChairs.Aibou.csproj
-c Release -r win-arm64 -p:PublishAot=true` publishes NativeAOT.
`run-matrix.ps1` builds the real Aibou project and compiles its resulting
`MusicalChairs.Aibou.dll` through csharpc, then separately compiles the raw C#
control from `csharpc\Program.cs` and `csharp-aibou\Simulation.cs`. The default
compiler is the LLVM 20 `win-arm64` build at
`D:\oss\tools\llvm-mingw\release\csharpc-0.2.0-alpha-win-arm64\csharpc.exe`;
pass `-CsharpcExe` to select another compiler. The runner requires verified AC
power and runs all contenders serially at each thread count before writing the
two scorecards.
