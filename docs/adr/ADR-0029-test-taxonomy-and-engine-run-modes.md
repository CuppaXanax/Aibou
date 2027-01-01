# ADR-0029: Test taxonomy and engine-owned run modes

## Status

Accepted for engine-owned run modes and the package tool workflow. Amends the
publish smoke described in
[ADR-0028 (package-first toolchain)](ADR-0028-package-first-game-toolchain.md)
once implemented, and builds on
[ADR-0025 (playable test failures)](ADR-0025-playable-test-failures.md).

## Context

`aibou publish` validates a packaged Windows build by running
`<game>.exe --smoke --software`. The jam template's `Main` parses that flag,
along with `--headless`, `--software` and `AIBOU_SMOKE_EXPECT_PIXEL`. The
tool therefore depends on game code that the user owns and can rewrite. The
check renders three frames of the first screen; it proves that the game boots,
not that its content loads.

Meanwhile `Aibou.GameTest` defines `[GameTest]`, `GameScenario`, replay
artifacts, JUnit output and `IGameTestHostFactory`, but nothing discovers
those tests, nothing implements the factory and no game uses them. Without an
engine contract for "run this build in a test mode", the tool's only option
was a flag in the template.

Discussions of testing also mixed separate ideas: "smoke" described both a
scope and a pipeline stage, and "snapshot" described a scope and an oracle.

## Decision

### Classify tests on four independent axes

| Axis | Values |
|---|---|
| **Scope**: what runs | Unit (one type, no host) · Integration (subsystems with a real host, usually headless) · GameTest (the game, driven by virtual input over fixed ticks) · End-to-end (the packaged artifact on its platform) |
| **Purpose** | Smoke (wide and shallow) · Build verification (is this build fit to hand to anyone) · Regression (pins a fixed bug) · Stress/soak (load and duration) · Benchmark (measures, does not assert) |
| **Oracle**: how a result is judged | Assertion · Snapshot/golden comparison · Metric threshold · Survival (no crash, hang or error) |
| **Loop**: who runs it and its budget | Inner (seconds, on save) · Outer (minutes, before push) · CI (per PR/merge) · Release (per candidate) |

A *gate* is not a kind of test. It is a policy that a loop enforces on a
test's result.

### Assign suites to loops

| Loop | Runs |
|---|---|
| Inner | Nearby unit tests, analyzers, incremental cook, hot reload |
| Outer | All unit tests, affected integration tests, the game's GameTests, one local publish |
| CI | Integration tests, the packaged build check per target, browser smoke, package API verification, AOT samples |
| Release | All targets and store builds, every level and scenario, stress/soak, benchmark baselines, staging uploads |

### Engine tests declare what they need

Engine tests carry an xUnit trait from `tests/Shared/TestCategory.cs` when they
need more than the CPU: `Gpu` (D3D12, WARP or Vulkan device), `Media` (ffmpeg),
`Network` (OS sockets, including loopback) or `Slow` (several seconds on its
own). Untagged tests must be fast and hermetic. The inner loop excludes every
category; the outer loop and CI run everything. A unit-test guardrail rejects
unknown categories and untagged tests that create a GPU device.

Categories describe the machine a test needs, not its size. Unit versus
integration is already expressed by the test project.

### The engine owns run modes

`Aibou.Core.Hosting.AibouRunOptions` parses reserved `--aibou-*` process
arguments before game code runs. `GameApplication.RunMain()` owns the normal
real-time loop and finite `verify` mode, which advances a fixed number of
frames, runs all `IAibouRunCheck` registrations, reports an exit code, and can
write a camel-case JSON result. Reserved arguments are stripped from
`GameApplicationBuilder.Args`; `--Aibou:Key=value` remains independent. V1 has
no environment-variable form.
[ADR-0039 (live game sessions)](ADR-0039-live-game-sessions.md) adds a third,
`session`, mode.

The renderer registers the packaged check: it waits for GPU completion, reads
the back buffer, reports its first RGBA pixel, and fails on dropped draws or
overlay quads. Verify-mode Windows and Linux platform registrations use a
windowless platform subsystem (zero native window handle), preserving an
offscreen back buffer without creating an OS window. `--aibou-software`
selects the software adapter for D3D12 and Vulkan when available.

`Aibou.Rendering` references the low-level `Aibou.Platform` abstractions to
own swap-chain setup, resize handling and close requests alongside render
graph composition. This deliberate dependency does not reach a platform
backend; it lets every app use the same presentation lifecycle. Jam templates
contain no test flags, synthetic input, readback assertion or hand-written
frame loop.

### The publish gate is a packaged build check

`aibou publish` runs the packaged native host in verify mode on software
graphics for three fixed-delta frames. It prints the check summary from the
result JSON and fails on a nonzero process exit code. `--expect-pixel` adds an
optional exact first-pixel assertion. Web publish retains its strict CDP
browser smoke. Verify does not claim to visit every cooked level; full content
coverage remains a game-specific follow-up.

### GameTest is the runner

Per ADR-0025, extend `Aibou.GameTest` rather than adding a second framework.
Games opt in with a separate test project. `aibou test` runs inner and outer
loop suites. CI and release are workflows that call the same commands.

## Deferred

Each item gets its own ADR when a real game needs it:

* GameTest discovery (reflection or source generator) and distributed
  execution.
* Snapshot and golden-image storage, comparison tolerances and update flow.
  Engine rendering goldens are covered by
  [ADR-0033 (golden image tests)](ADR-0033-golden-image-tests.md); game-owned
  snapshots remain deferred.
* Stress, soak and benchmark infrastructure and result reporting.
* Multiplayer and network-condition fixtures. The attributes exist; no game
  exercises them yet.

## Follow-up work

1. **Done:** Implement `--aibou-run` in the host with a build verification
   mode, and switch `aibou publish` to it.
2. **Done:** Remove test flags and pixel checks from the jam templates; update
   `docs\jam.md` and the CI generated-game steps.
3. Implement `IGameTestHostFactory` and a minimal runner behind `aibou test`.
4. **Done:** Add `aibou cook` as a front end over the SDK's
   `AibouCookContent` target, not a second cook implementation.
5. **Done:** Add desktop `aibou watch` using `dotnet watch run` and the
   template's Debug content hot reload. Browser watch rebuilds the Web host,
   serves the last successful output, and reloads the tab after a successful
   build; it does not use .NET hot reload for WebAssembly. Remote asset push
   remains deferred.
6. Later: hot reload of cooked rather than source content, so the inner loop
   exercises the shipped formats.

Unrelated issue found during this work: a full `-c Release` build of
`samples\Aibou.Samples.WebDemo` fails on this machine because the WebAssembly
SDK generates a malformed `pinvoke-table.h`. CI compiles that project only
with `-t:Compile` and is unaffected.

## Consequences

Publishing no longer depends on template test code, and a game that rewrites
`Main` keeps a working native publish gate when it uses `GameApplication`.
The fixed frame count and result JSON are shared contracts between the engine
and tool. Full level traversal and remote asset push remain future work.

## Open questions

* Should run modes also be reachable through an environment variable, for
  platforms where launch arguments are awkward, such as consoles and store
  launchers?
* What counts as a level for games that do not use the level streaming
  manifest?
