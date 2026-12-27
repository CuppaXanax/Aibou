# Comparing captured frames

Use the .NET 11 SDK from the repository root. No game process, device or
browser server is needed. For example, compare two deliberately different
poses from the portrait suite:

```powershell
$goldens = 'tests\Aibou.IntegrationTests\Goldens'
dotnet run --file scripts\Compare-RenderFrames.cs -c Release -- `
    "$goldens\npr-face-hair-rest.png" "$goldens\npr-face-hair-turn.png" `
    "$env:TEMP\portrait.html" --region 12,8,96,96
```

Open the HTML locally. Drag the wipe to see A on the left and B on the
right. Switch to the 8x error heatmap to locate edges that moved, zoom, then
point at a pixel to see both RGB triplets and the absolute channel differences.
The report embeds the compared images, so it can travel as a single CI artifact.
It does not update goldens, even if `AIBOU_UPDATE_GOLDENS` is set.

For a regression gate, capture **the same pose**, camera, seed and simulation
time on both runs. Compare the whole image first, then use a separate region
for small features such as a moving eyelid or a cluster seam:

```powershell
dotnet run --file scripts\Compare-RenderFrames.cs -c Release -- `
    baseline.png candidate.png eyelid.html --region 80,64,32,16 `
    --max-rmse 1.5 --min-ssim 0.99
exit $LASTEXITCODE
```

The limits are examples, not universal renderer budgets. Omit both to preview.
Exit `0` means preview or within limits, `1` means a limit failed (report
still written), and `2` means invalid input. Regions use top-left pixel
coordinates and must fit both frames. Inputs must have the same dimensions,
be non-interlaced RGB/RGBA8 PNGs, and provide at least 8x8 pixels for SSIM.

`GameTestImageComparison` measures RGB RMSE in byte units and SSIM on
Rec. 709 luminance. Here **changed** counts any nonzero RGB difference;
alpha is ignored. The heatmap amplifies the largest channel error, not the
metric itself. For linear HDR or depth regressions, compare the source
attachment numerically before display mapping instead.

## Collect paired evidence on Windows

For integration theories with `"d3d12"` and `"vulkan"` arguments, use the
Windows Vulkan SDK, x64 Mesa lavapipe and an x64 .NET 11 runtime (set
`DOTNET_ROOT_X64` on Arm64). Build once, then run the two backends serially:

```powershell
dotnet build tests\Aibou.IntegrationTests -c Release
if ($LASTEXITCODE) { throw 'Build failed' }
$out = Join-Path $env:TEMP "aibou-$([guid]::NewGuid())"
.\scripts\Test-RendererPair.ps1 -Icd C:\mesa\lvp_icd.x86_64.json `
    -Cases VFXDiagnosticsGpuTests,GridComputeGpuTests -OutputDirectory $out
dotnet run --file scripts\Compare-RenderFrames.cs -c Release -- `
    "$out\d3d12\vfx-diagnostics-d3d12.png" "$out\vulkan\vfx-diagnostics-vulkan.png" `
    "$out\diagnostics.html" --max-rmse 0
```

`-Cases` accepts test class or method name fragments. The runner checks for
matching discovery, no skips, CPU-only Vulkan, active validation and traced
submissions. Each backend directory contains discovery, console and TRX logs
plus any artifacts the selected fixtures write to `AIBOU_CREATIVE_CAPTURES`.
Vulkan here is a software correctness check, not a hardware performance sample.
