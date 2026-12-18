# ADR-0030: Release-ready engineering system

## Status

Proposed. A backlog with an order, not a design. Records what must be true
before Aibou accepts outside pull requests, and what was already done.
Builds on [ADR-0029 (test taxonomy)](ADR-0029-test-taxonomy-and-engine-run-modes.md).

## Context

Aibou is being prepared for a possible open-source release. The engineering
system has three jobs:

1. **Let less capable contributors succeed.** People and mid-tier models
   (Sonnet- or Luna-class) should be able to fix a bug, extend a subsystem
   or bring up a plugin by following repository instructions. They should
   not need to reverse-engineer the CI.
2. **Guard the engine against regressions** from outside contributors and
   from agents that make plausible but wrong changes.
3. **Keep the quality bar consistent** by catching whole classes of
   anti-patterns, in code and in prose, with tools rather than reviewer
   attention.

The foundation is strong. `src/` builds with warnings as errors,
`AnalysisLevel` latest-all, 13 custom analyzers and PublicAPI ledgers.
Unit tests act as architectural guardrails for layering, raw shaders and
hardcoded paths. CI verifies packages, AOT consumers, generated games and
browser builds.

The gaps are in the system around the code. There is no license and no
contributor policy. Contributor instructions are scattered. `tools/` is held
to a lower bar than `src/`. Dependencies are not centrally managed. Nothing
checks prose. Nothing stops a pull request from weakening the guardrails
themselves.

## Done

- **DXC is not redistributed.** Aibou.Sdk references Microsoft's
  `Microsoft.Direct3D.DXC` package as a private dependency instead of copying
  its binaries. That package's `LICENSE-MS.txt` limits redistribution to a
  distributables list it does not include.
- **Third-party notices.** `THIRD-PARTY-NOTICES.md` inventories dependencies
  by how they reach users, and every package carries it.
- **Test categories.** `Gpu`, `Media`, `Network` and `Slow` traits are
  enforced by a guardrail test (ADR-0029). The inner loop runs in seconds.
- **One command that matches CI.** `./build.ps1 ci` is the framework workflow's
  only build step, and the Linux workflow calls `linux-*` stages. A CI failure
  reproduces locally with the same stage name. The redundant Windows job in
  `ci.yml` is gone, and the pre-commit hook no longer runs tests.

## Decisions for the owner

These are not engineering choices, and nothing below should be implemented
before they are made. This list is not legal advice.

1. **License.** Common choices for engines and libraries are MIT,
   Apache-2.0, or the dual license `MIT OR Apache-2.0` used by the Rust
   ecosystem and Bevy. Apache-2.0 adds an explicit patent grant and a
   patent-retaliation clause. Until a license is chosen, remove
   `PackageLicenseExpression` from `Directory.Build.props`: it currently
   tells NuGet the packages are MIT.
2. **Contribution terms.** A Developer Certificate of Origin (DCO; a
   `Signed-off-by` line per commit, checked by a bot) or a Contributor
   License Agreement (CLA). A DCO has less friction. A CLA keeps relicensing
   possible. Decide before merging the first outside pull request, because
   it cannot be applied retroactively.
3. **AI-assisted contributions.** Whether they are accepted, and what the
   contributor attests to. This belongs in `CONTRIBUTING.md`.

## Backlog

### Before the first outside pull request

Repository and governance:

- Add `LICENSE`, `CONTRIBUTING.md` (build, test loops, how to pick work, the
  AI policy, DCO/CLA), `SECURITY.md` (private vulnerability reporting),
  `CODE_OF_CONDUCT.md`, and issue and pull request templates. The pull
  request template should ask which loop was run and which ADR applies.
- Add `CODEOWNERS` and protect `main`: required checks, required review,
  linear history, no force pushes.
- Require approval before workflows run for first-time contributors.
- Pin third-party actions to full commit SHAs. Keep `permissions:
  contents: read` as the workflow default.
- Clean up the repository root: move `M1.REFACTOR.PLAN.MD` into `docs/`, and
  keep media (`*.mp4`) out of git or in Git LFS.

Instructions for agents and people:

- Add a root `AGENTS.md`: the layering map, "everything is v1", how to run
  the inner and outer loops, where ADRs live, and which files are generated.
  Add short per-area `AGENTS.md` files where the rules differ (`src/graphics`
  shaders, `src/platforms/*/ts` bridges, `tools/`).
- Have stage failures name the fix. An agent that sees
  `[build] FAILED: api` should be told which ledger to edit and how.

Guardrails that protect the guardrails:

- Add a CI check that flags diffs which weaken enforcement and requires
  CODEOWNERS approval for them:
  - new `#pragma warning disable`, `[SuppressMessage]` or `NoWarn`;
  - `.editorconfig` severity downgrades;
  - skipped, deleted or category-retagged tests;
  - edits to `PublicAPI.Shipped.txt`;
  - changes to `TestCategory`, the guardrail tests, or `build.ps1`.
- Make tests that silently `return` when a GPU, Vulkan runtime or tool is
  missing report as skipped instead. Use `Assert.Skip` (xUnit v3) or a
  skippable-fact helper. A green run should mean the test ran.

### Before 1.0

Hold `tools/` to the `src/` bar:

- Add `tools/Directory.Build.props` with warnings as errors, the analyzers,
  and PublicAPI ledgers for anything shipped in a package (Aibou.Tool,
  Aibou.Cooker).

Dependencies and supply chain:

- Adopt central package management (`Directory.Packages.props`), with
  NuGet audit set to fail on high-severity advisories.
- Add Dependabot or Renovate for NuGet, npm and GitHub Actions.
- Add a check that `THIRD-PARTY-NOTICES.md` lists every shipped package
  reference, so the notices cannot drift.
- Turn on SourceLink, `ContinuousIntegrationBuild`, deterministic packages,
  package validation against the last shipped baseline, an SBOM, and
  signing or build provenance for released packages.
- Have `aibou publish` place third-party notices in game output, since games
  redistribute these runtime dependencies.

Code-level anti-patterns:

- Add BannedApiAnalyzers with a repository list:
  - `DateTime.Now` and `UtcNow` in simulation code;
  - `Task.Wait`, `.Result` and `GetAwaiter().GetResult()` outside hosts;
  - shared `Random`;
  - `Console` in engine assemblies;
  - file IO in runtime assemblies that should go through content.
- Enforce `dotnet format` style (not only whitespace) on changed files.

Prose:

- Add markdownlint and a link checker (for example lychee) on `docs/` and
  READMEs.
- Add cspell with a project dictionary.
- Add Vale with a small style that bans the patterns reviewers keep
  correcting: hedging, marketing adjectives, undefined acronyms, and future
  tense for shipped behavior.

Performance:

- Compare benchmark results against stored baselines with thresholds,
  instead of only checking that reports are complete.

### Later

- Speed up `RepoSources_ContainNoHardcodedAbsoluteFilesystemPaths` (about
  40 s). The `AIBOU005` analyzer already covers `src/`, so the scan could
  cover only projects that lack the analyzer.
- Fix the local `-c Release` build of `samples/Aibou.Samples.WebDemo`. The
  WebAssembly SDK generates a malformed `pinvoke-table.h`. CI only compiles
  that project, so CI does not catch it.
- Merge the Linux job into the framework workflow as a second job once the
  `linux-*` stages have run on `build.ps1` for a while, so there is one
  workflow and one required check.

## Consequences

Contributors and agents get one entry point, one set of instructions and
failures that name their fix. Reviewers spend attention on design rather than
on style, layering or a quietly weakened check. The cost is more CI time and
more files at the root. That is the expected shape of a public engine.

## Open questions

- Does the guardrail-weakening check block the pull request, or only label
  it and request a CODEOWNERS review?
- Should agent-authored pull requests be identified (a label or a trailer)
  for review routing, separate from the contribution policy?
