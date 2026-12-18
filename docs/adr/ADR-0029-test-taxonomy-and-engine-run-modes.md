# ADR-0029: Test taxonomy and engine-owned run modes

## Status

Proposed. Records decisions and a deliberately deferred backlog. Amends the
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

The host recognizes a reserved launch argument (`--aibou-run <mode>`) before
game code runs, and reports through exit codes and a machine-readable result
file. Game code cannot disable or reimplement it. The jam templates contain no
test code: `--smoke`, `--headless`, `--software` and
`AIBOU_SMOKE_EXPECT_PIXEL` are removed from them.

### The publish gate is a packaged build check

`aibou publish` gates on a build verification mode in the packaged build. It
boots, loads every level in the cooked level manifest and renders a fixed
number of frames for each, on WARP on Windows and through the CDP browser smoke on web. Any
missing shader variant, missing asset or unhandled exception fails the
publish. This visits all cooked content rather than only the first screen.

### GameTest is the runner

Per ADR-0025, extend `Aibou.GameTest` rather than adding a second framework.
Games opt in with a separate test project. `aibou test` runs inner and outer
loop suites. CI and release are workflows that call the same commands.

## Deferred

Each item gets its own ADR when a real game needs it:

* GameTest discovery (reflection or source generator) and distributed
  execution.
* Snapshot and golden-image storage, comparison tolerances and update flow.
* Stress, soak and benchmark infrastructure and result reporting.
* Multiplayer and network-condition fixtures. The attributes exist; no game
  exercises them yet.

## Follow-up work

1. Implement `--aibou-run` in the host with a build verification mode, and
   switch `aibou publish` to it.
2. Remove test flags and pixel checks from the jam templates; update
   `docs\jam.md` and the CI generated-game steps.
3. Implement `IGameTestHostFactory` and a minimal runner behind `aibou test`.
4. Add `aibou cook [--target]` as a front end over the SDK's
   `AibouCookContent` target, not a second cook implementation.
5. Add `aibou serve --watch`, hosting `RemoteAssetPushServer` for browser hot
   reload; document `dotnet watch` for desktop.
6. Later: hot reload of cooked rather than source content, so the inner loop
   exercises the shipped formats.

Unrelated issue found during this work: a full `-c Release` build of
`samples\Aibou.Samples.WebDemo` fails on this machine because the WebAssembly
SDK generates a malformed `pinvoke-table.h`. CI compiles that project only
with `-t:Compile` and is unaffected.

## Consequences

Publishing no longer depends on template code, and a game that rewrites
`Main` keeps a working publish gate. Visiting every level makes publish slower
for large games under WARP; the mode may need a frame budget per level. The
run-mode argument becomes a public contract between the host and the tool and
must be versioned with them.

## Open questions

* Should run modes also be reachable through an environment variable, for
  platforms where launch arguments are awkward, such as consoles and store
  launchers?
* What counts as a level for games that do not use the level streaming
  manifest?
