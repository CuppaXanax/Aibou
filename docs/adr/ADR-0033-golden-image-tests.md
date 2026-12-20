# ADR-0033: Golden image tests for engine rendering

## Status

Accepted. This ADR covers engine-owned rendering goldens, starting with the NPR face and hair close-up. It fills
the golden-image item that
[ADR-0029 (test taxonomy)](ADR-0029-test-taxonomy-and-engine-run-modes.md) deferred. Game-owned snapshots stay
deferred.

## Context

NPR regressions are visual: an outline that stipples below one pixel, a shade band that moves, or a pose that no
longer turns the hair with the head. The existing D3D12 integration tests only check that a frame is not blank and
that it changed. Those checks catch crashes, not look regressions.

The lookdev models used to judge the look carry licences that forbid redistribution, so they cannot be test
fixtures.

## Decision

### Fixture

The fixture is generated in code (`NprGoldenFixture`), so it is rights-clear by construction. It is an egg-shaped
face, a hair cap with a fringe and five bang clumps, and eyes and a mouth with outline width 0. All parts are
skinned to a `head` joint under a `neck` root. Third-party assets are never committed. The repository contains no
private assets and no private-asset goldens.

### Determinism

The test renders on the D3D12 WARP (software) adapter. Every source of variation is off: sky, SSAO, probe GI,
bloom, FXAA, TAA, temporal jitter and motion blur. The tonemap is `None` at exposure 1 with no vignette, so the
golden records shading rather than a curve. Each still renders at 2× and is box-filtered in linear light
(`GameTestSupersampleResolver`). The test renders rest, then a head turn, then rest again. Rest-again must equal
the first rest exactly, or the test fails with a determinism sheet.

### Comparison

`GameTestImageComparison` reports:

- RMSE over 8-bit RGB;
- SSIM on Rec. 709 luminance over 8×8 windows at stride 4;
- mean and max absolute error;
- the fraction of pixels whose largest channel error exceeds 2.

A golden passes when RMSE ≤ 2.0 and SSIM ≥ 0.98. That margin absorbs WARP and shader-compiler updates, not content
changes. Tighten the margin after the first goldens show their real run-to-run spread.

### Storage and update

Goldens are PNGs beside the test in `tests\Aibou.IntegrationTests\Goldens`, located with `[CallerFilePath]`.

`AIBOU_UPDATE_GOLDENS=1` (or `true`) rewrites them instead of comparing. When a golden is missing, the test writes
`<name>.actual.png` and fails, naming that variable.

On a mismatch, the test writes these files to `AIBOU_TEST_ARTIFACTS\golden`, or to `artifacts\golden` under the
test output folder when the variable is not set:

- `<name>.actual.png` and `<name>.expected.png`;
- `<name>.diff.png`, a heat map;
- `<name>.sheet.png`, the three side by side.

The failure message carries the metrics.

Goldens change only in a commit that explains the visual change. Reviewers inspect the PNGs.

### Scope

Only WARP is covered. Hardware adapters differ in rasterisation rules and are not compared against these goldens.
The tests carry the `Gpu` category and run with the other D3D12 integration tests.

## Consequences

- Outline floors, shade bands, skinning of head-attached parts and the display transform are now
  regression-tested for pixels, not just for "not blank".
- A renderer change that intentionally alters the look must regenerate the goldens and justify the change.
- The PNG codec, resolver, metrics and golden assertion live in `Aibou.GameTest.Rendering`. Games can reuse them
  once game-owned snapshots are designed.
- The comparison tolerances are provisional until measured on CI.
