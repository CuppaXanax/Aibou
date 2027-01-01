# ADR-0024: From a live Playground experiment to a published toy

## Status

Proposed. Start with templates and sample helpers, not another runtime.

## Context

Changing a spring constant should not mean rebuilding an application.
Sharing the result should not require shipping a compiler. The existing
[Aibou.Playground](../../demos/Aibou.Playground/Aibou.Playground.csproj)
is a desktop demo, not the reusable development host of the same name.
The [Jam template](../../templates/Jam/.template.config/template.json)
already offers a small starting point.

## Decision

**Keep the experiment an ordinary Aibou application.** Offer toy, game and
shader templates with explicit native and browser choices. Supply sample
assets, primitive shapes, a ground plane, default cameras, input shortcuts,
seeded randomness, simple loading and spawning, optional physics and debug
drawing. Let the author replace each default with the underlying public API.
Do not hide the service cost or introduce a second scheduler.

1. **Tweak.** Use generated metadata for a small parameter panel. Distinguish
   edits that apply at the next boundary from those that need respawn, reset
   or resource recreation. Preserve the last good configuration. Offer pause,
   slow motion and single-step under [ADR-0015](ADR-0015-application-session-and-world-lifetimes.md).
   Prioritize this over a general visual level editor.
2. **Explore.** An optional trusted desktop REPL (“Aibou Interactive”) keeps
   a viewport and session alive. Use CoreCLR and Roslyn here only. Scope
   callbacks to the session and remove them on replacement or reset. Save
   useful commands as C# for a normal build. No new scripting language,
   browser compiler, remote evaluator or production dependency on JIT.
3. **Reproduce.** Expose headless frame runs, scene inspection, input replay,
   parameter edits, profiling, screenshots, video and tests through a CLI
   with structured errors and exit status. A notebook, editor, CI job or
   coding agent consumes the same operations. No bespoke AI runtime.
   [ADR-0039](ADR-0039-live-game-sessions.md) delivers frame stepping,
   inspection, input replay and screenshots.
4. **Publish.** A toy manifest names the entry point, description, thumbnail,
   controls, asset and backend requirements. Cook and validate a release
   build before publishing to the browser Arcade. Reject native-only
   requirements rather than shipping a broken entry. Keep development
   helpers and arbitrary code execution out of published toys.

### Assemblies and dependency direction

Names omit `Aibou.`. Arrows point to dependencies.

| Consumer → dependencies | Existing boundary or proposed addition |
|---|---|
| `Templates` → public application APIs in generated projects | Existing template pack outside `src`; toy, game and shader presets proposed |
| Playground helpers → GameApplication, Runtime, Content, Input and selected World, Physics, Drawing or Rendering services | Proposed reusable surface, not a reference to the demo executable |
| Inspector and REPL → helpers, Development, chosen UI; desktop REPL → Roslyn | Proposed tool hosts; existing Development → Core, Content supplies development infrastructure |
| CLI and notebook → GameTest fixtures, diagnostics and selected capture providers | Proposed front ends over [replay evidence](ADR-0025-playable-test-failures.md) and [movie output](ADR-0018-virtual-production.md) |
| Arcade publisher → release build, Cooker, Platform.Web and RHI.WebGpu where needed | Proposed publishing tool; `Aibou.Cooker` already exists under `tools` |

Use `Aibou.Analyzers` and `Aibou.Shaders.Generator` as build tooling, not
runtime services. The suggestion to replace LINQ globally or ban it through
a blanket diagnostic conflicts with [ADR-0012](ADR-0012-framework-contracts.md);
keep ZLinq opt-in. Packaging Shaders or other libraries independently on
NuGet does not require adopting a gameplay framework.

## Consequences

There are two development experiences to keep honest. Save a REPL experiment,
rebuild without scripting, replay the recorded actions and compare the result
with the published toy. Measure time to first interaction and package size.
A successful Windows demo is not a browser compatibility test.

The proposed hosted creation service, puppet studio, robotics training,
desktop shell and visualization frameworks are possible consumers, not
engine requirements. The author explicitly declined `Aibou.Twins` (industrial
telemetry → simulation) and the Java-compatible server experiment. Neither
belongs in the project plan.

## Open questions

* Which conveniences repeat enough across toys to justify a library rather
  than template code? How should the demo and reusable host avoid a name clash?
* What minimum manifest, licensing checks and browser capabilities does an
  Arcade entry need? Which inspector operations can survive hot reload?
