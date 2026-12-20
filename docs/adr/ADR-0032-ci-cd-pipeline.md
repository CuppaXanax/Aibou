# ADR-0032: CI/CD pipeline

## Status

Proposed. Not started; scheduled after jam mode. Refines the CI items in
[ADR-0030 (release-ready engineering system)](ADR-0030-release-ready-engineering-system.md)
and keeps [`build.ps1`](../../build.ps1) as the single source of truth.

## Context

CI grew one workflow at a time:

- `framework.yml` ("Framework contracts") is the real pipeline. It runs
  `./build.ps1 ci` as one serial Windows job: bridges, build, format, test,
  api, aot, packages, demos, rehearse. Locally that is about 13 minutes on an
  ARM64 workstation; hosted runners are slower. A late failure costs a full
  rerun, and independent stages never overlap. The name dates from when it
  only checked framework contracts and means nothing to a new contributor.
- `ci.yml` ("Aibou CI (Linux)") runs a hand-picked Linux subset
  (`linux-*` stages): no packages, no AOT, one rehearsal.
- Nothing is delivered. Packages are packed and discarded; only `.trx` files
  are uploaded. Every package is `0.1.0`, so any cache that has seen one build
  silently serves it forever. This already broke the packages stage once: the
  .NET tool resolver cache ran a stale `aibou.tool`.
- Hygiene gaps: no `concurrency` cancellation, no NuGet cache, docs-only
  changes run everything, third-party actions are not pinned to SHAs, test
  failures are only visible inside artifacts, and performance reports are
  checked for completeness but not compared with a baseline.

## Decision

### One stage list, many jobs

`build.ps1` stays the only place that knows how to build, test, pack or
verify. Workflows only choose stages, runners and triggers. `./build.ps1 ci`
keeps running the full sequence serially for local reproduction. Every job
prints the exact local command that reproduces it.

Platform stages lose the `linux-` prefix. A stage runs on the current host
and skips with a message when the host cannot run it (for example D3D12 on
Linux). `-List` shows which stages apply to the current host.

### `ci.yml` — "CI" (pull requests and pushes to `main`)

| Job | Runner | Stages |
|---|---|---|
| `lint` | ubuntu-latest | format (against the PR base), api ledgers, guardrail-weakening check (ADR-0030), later markdown/link/spelling checks |
| `build-test` | matrix: windows-latest (D3D12 on WARP), ubuntu-latest (Vulkan on Lavapipe) | build, test (`-Loop ci`) |
| `packages` | windows-latest | bridges, packages; uploads `.nupkg`, the template and the Windows and Web jam builds as artifacts |
| `aot` | matrix: windows-latest, ubuntu-latest | aot |
| `demos` | matrix: windows-latest, ubuntu-latest | demos, rehearse (every demo with `--rehearse`) |
| `ci-ok` | ubuntu-latest | `needs:` all of the above; fails if any failed or was cancelled |

- **One required check:** `CI / ci-ok`. Adding or renaming jobs never touches
  branch protection.
- `concurrency: ci-${{ github.ref }}` with `cancel-in-progress` for pull
  requests, not for `main`.
- Docs-only changes (`docs/**`, `*.md`) run `lint` and `ci-ok` only. Path
  filtering happens in a `changes` job so `ci-ok` still reports.
- NuGet packages are cached by a hash of `**/*.props`, `**/*.targets` and
  `**/*.csproj`. npm uses `setup-node` caching.
- Test results are published to the job summary (and as PR annotations) from
  the `.trx` files; the files are still uploaded.
- Expected wall-clock is the longest job, `packages`, rather than the sum.
- Windows ARM64 is not in PR CI while the repository is private (hosted ARM64
  Windows runners are free only for public repositories). It moves into the
  `build-test` matrix when the repository goes public.

### `nightly.yml` — scheduled and manual

- `stress` and `perf`. Perf compares against baselines stored in the
  repository with thresholds, and fails on regressions (ADR-0030 backlog).
- The full matrix, including Windows ARM64 once runners are available.
- Packs with a unique prerelease version and publishes to GitHub Packages.

### `release.yml` — on a `v*` tag

- Packs with the tag's version. Generates an SBOM and build provenance
  (`actions/attest-build-provenance`).
- Creates a GitHub Release with the packages, the template and the sample game
  builds.
- The license prerequisite for publishing to nuget.org is satisfied
  (`Apache-2.0`, ADR-0030). Releases go to GitHub Packages until nuget.org
  publishing is enabled.

### Versioning

The API stays v1 with no back-compatibility shims. Package versions become
unique per build so caches can never serve stale bits:

- local and unversioned builds: `0.1.0-dev`;
- CI: `0.1.0-ci.<run number>`;
- nightly: `0.1.0-nightly.<yyyyMMdd>.<run attempt>`;
- releases: the tag (`v0.1.0` → `0.1.0`).

`Directory.Build.props` owns the version prefix; `build.ps1` passes the
suffix. The template's `.config/dotnet-tools.json` and package references use
the packed version, which the `packages` stage already generates.

The `packages` stage evicts `aibou.tool` from the CLI tool resolver cache.
Once versions are unique, remove that workaround.

### Workflow security

- `permissions: contents: read` by default; only `release.yml` and the
  nightly publish job get `packages: write`, `id-token: write` and
  `attestations: write`.
- Pin every third-party action to a full commit SHA, kept current by
  Dependabot (ADR-0030).
- Require approval before workflows run for first-time contributors.
- Keep the SHA-256 checkout working: verify `actions/checkout` with the
  repository's object format, or use the explicit `git init
  --object-format=sha256` step everywhere.

## Migration

1. Rename platform stages and add host skipping in `build.ps1`; keep
   `linux-*` as aliases for one change only, then delete them (v1 rule: no
   lingering compatibility).
2. Add versioning (`-dev` locally, `-ci.N` in CI) and remove the tool-cache
   workaround.
3. Replace `framework.yml` and `ci.yml` with the new `ci.yml`. Switch branch
   protection to `CI / ci-ok` in the same change.
4. Add `nightly.yml` with perf baselines, then `release.yml`.
5. Update ADR-0030's "Done" list and its "merge the Linux job" item, and the
   CI section of `docs/engineering-standard.md`.

## Consequences

Contributors see one workflow named "CI" and one required check, with failures
that name the stage and the local command. Feedback is roughly three times
faster because independent stages overlap. Every build produces something a
person can download and play. The cost is more runner minutes (several jobs
rebuild the solution) and a little more YAML, which stays thin because
`build.ps1` does the work.

## Open questions

- Should `build-test` share build output with later jobs through artifacts,
  trading upload time for rebuild time? Measure first.
- Should Linux run the browser smoke (Chrome with WebGPU on Lavapipe), or does
  Windows coverage suffice?
- Does the nightly perf gate fail the run or open an issue?
