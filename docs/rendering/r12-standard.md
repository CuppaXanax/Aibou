# R12: Packaged Standard scene

This focused installed-package gate uses the same source-defined
`r12-standard-light-probe-v1` scene on native desktop and browser WebGPU.
The scene is a 128x128 opaque PBR card under a directional light. The
acceptance changes only the light intensity, checks a visible pixel delta,
and records the cooked renderer profile and 60 frame-submission timings.
The renderer uses `AddStandard3DRenderer()` with sky, SSAO, probe GI, local
shadow slots, ray queries, path tracing and hardware RT passes disabled.
Cooked metadata and runtime options are checked; a missing Standard pass,
incompatible profile or unsupported capture is an explicit rejection rather
than a fallback to the 2D fixture.

Native reports use RGBA8 back-buffer readback; browser reports use canvas
screenshots at the same resolution. Both report archive bytes and variants,
pipeline count where available, mean/p95 `host.Tick` CPU submission time,
and mean RGB delta, changed-pixel count and maximum channel delta. Timing
excludes GPU completion, so it is not an end-to-end GPU frame budget. The
browser harness also records the adapter and preserves before/after PNGs.
Native currently runs a normal installed-package publish; browser runs normal,
no-build and trimmed publishes. Existing platform/backend validation accepts
Windows D3D12/Vulkan, Linux Vulkan and browser WebGPU, and rejects other pairs.
Native backends must be run serially.

## Results and limitations

The runner writes `artifacts\<platform/backend>\standard-summary.json` under
its external fixture root. It does not certify the full Standard capability
matrix or parity across different adapters. Treat each backend's result as
its own measurement; compare scene identity, feature settings and image-delta
method, not raw timing values across devices. The browser's timing is
JavaScript-hosted `host.Tick` submission wall time, not GPU completion.

Do not reuse historical binaries or an unprovenanced feed as evidence for a
source revision.

Windows ARM64 acceptance ran serially on the [R12 machine](r12.md) against
the freshly packed 0.1.0 feed (`Aibou.Sdk` nupkg SHA-256
`D2719C2D5CC4124165F43DB94AA6CCAA5246773788DD80C7687EECE86B75337F`).
Both direct cook and normal installed-package publish passed. Both native
devices passed the hardware check. The Standard gate rejects
software adapters. A separate exploratory D3D12 WARP run is excluded.

| Backend | Archive bytes | Variants | Pipelines | Mean submit (ms) | p95 submit (ms) | Changed pixels | Mean RGB delta | Max channel delta |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Windows D3D12 | 534,814 | 110 | 2 | 0.3241 | 0.8213 | 5,476 | 15.0925 | 55 |
| Windows Vulkan | 796,955 | 110 | 2 | 0.3152 | 0.5566 | 5,476 | 15.0925 | 55 |
| Edge WebGPU AOT | 1,830,452 | 72 | not recorded | 0.3800 | 0.5000 | 5,476 | 15.0925 | 55 |
| Edge WebGPU no-build | 1,830,452 | 72 | not recorded | 0.7600 | 1.2000 | 5,476 | 15.0925 | 55 |
| Edge WebGPU trimmed interpreter | 1,830,452 | 72 | not recorded | 1.2900 | 2.6000 | 5,476 | 15.0925 | 55 |

Edge reported a hardware adapter on Windows ARM64. Direct WebGPU cook
took 18,566.542 ms. The timings are host `Tick` submission measurements,
not GPU frame times. Matching aggregate deltas do not prove byte-identical
images. Native Linux Vulkan and other hardware families remain unmeasured.

The initial WebGPU run rejected `SkyPS` group 1 binding 6 even though sky
was disabled. `MainGeometryPass` now skips that pipeline when disabled;
this does not validate an enabled sky on WebGPU. The trimmed interpreter
also needs a separate intermediate directory: sharing the preceding AOT
output reproduced a Mono `interp.c:4135` startup assertion.

## Commands

When a fresh feed is needed, build it once from the source revision being
tested. The package acceptance runs below consume that feed; do not run the
pack command in a lightweight validation-only session:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$feed = Join-Path $HOME "aibou-r12-standard-feed-$runId"
dotnet msbuild tools\Aibou.Packages.proj -t:PackAll `
  -p:Configuration=Release "-p:PackageOutputPath=$feed"
```

With that feed, execute the two Windows native backends **one at a time**.
The dependency source is the local NuGet cache so the runner does not depend
on public NuGet TLS:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$fixture = Join-Path $HOME "aibou-r12-standard-d3d12-$runId"
pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 -PackageFeed $feed -FixtureRoot $fixture `
  -DependencySource "$HOME\.nuget\packages" `
  -DxcPath 'C:\VulkanSDK\Bin\dxc.exe' -StandardAcceptance
```

```powershell
$runId = [guid]::NewGuid().ToString('N')
$fixture = Join-Path $HOME "aibou-r12-standard-vulkan-$runId"
pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend Vulkan -PackageFeed $feed -FixtureRoot $fixture `
  -DependencySource "$HOME\.nuget\packages" `
  -DxcPath 'C:\VulkanSDK\Bin\dxc.exe' -StandardAcceptance
```

Browser execution uses the same package feed and scene. Ensure
`$fixture` contains `node_modules\playwright` before invoking the runner:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$fixture = Join-Path $HOME "aibou-r12-standard-webgpu-$runId"
npm install --prefix $fixture playwright
pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform browser -Backend WebGPU -PackageFeed $feed -FixtureRoot $fixture `
  -DependencySource "$HOME\.nuget\packages" `
  -DxcPath 'C:\VulkanSDK\Bin\dxc.exe' `
  -NagaPath "$HOME\.cargo\bin\naga.exe" -StandardAcceptance
```
