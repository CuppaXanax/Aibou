# Rendering golden images

`NprGoldenE2ETests` compares a procedural face and hair close-up (`NprGoldenFixture`) against the PNGs in this folder.
The fixture is generated in code, so the goldens contain no third-party assets and can be committed.

| File | Content |
| --- | --- |
| `npr-face-hair-rest.png` | 192×192 rest pose, 2× supersampled in linear light |
| `npr-face-hair-turn.png` | Same camera after a 0.55 rad head yaw and 0.12 rad pitch |
| `prism-movie-portrait-window.png` | 90x160 procedural portrait and bright window, frame 1 of `PrismMovieDeliveryTests`, manual exposure and Reinhard preview |

## Updating

Goldens are produced only on the D3D12 WARP (software) adapter. Hardware GPUs are not covered by these tolerances.

```powershell
$env:AIBOU_UPDATE_GOLDENS = '1'
dotnet test tests\Aibou.IntegrationTests --filter "FullyQualifiedName~NprGoldenE2ETests"
# For a deliberate change to movie delivery, select only the portrait test instead:
# dotnet test tests\Aibou.IntegrationTests --filter "FullyQualifiedName~PrismMovieDeliveryTests"
Remove-Item Env:AIBOU_UPDATE_GOLDENS
```

Inspect the new PNGs before committing them. Update goldens in a separate commit that explains the visual change.

## Failures

When a golden is missing or out of tolerance (RMSE above 2.0 or SSIM below 0.98 on 8-bit sRGB), the test writes
these files to `$env:AIBOU_TEST_ARTIFACTS\golden`, or to `artifacts\golden` under the test output folder when the
variable is not set:

- `<name>.actual.png` and `<name>.expected.png`
- `<name>.diff.png`: a heat map (gray means unchanged; blue, then yellow, then red as the error grows)
- `<name>.sheet.png`: expected, actual and diff side by side

See [ADR-0033](../../../docs/adr/ADR-0033-golden-image-tests.md).
