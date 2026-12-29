# Installed shader SDK package gate

`Invoke-PackagedSdkTests.ps1` consumes the `.nupkg` feed produced by
`tools\Aibou.Packages.proj`, installs `Aibou.Tool`, and restores `Aibou.Sdk`
into a package cache outside the checkout. Its generated consumer projects and
published outputs also live under `FixtureRoot`, which must be outside the
checkout.

Examples:

```powershell
pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 `
  -PackageFeed artifacts/packages `
  -FixtureRoot ..\aibou-sdk-d3d12 `
  -DxcPath C:\VulkanSDK\Bin\dxc.exe

pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform linux -Backend Vulkan `
  -PackageFeed artifacts/packages `
  -FixtureRoot ../aibou-sdk-linux-vulkan `
  -DxcPath /opt/vulkan-sdk/bin/dxc -NagaPath ~/.cargo/bin/naga

pwsh -NoProfile -File tests/_packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform browser -Backend WebGPU `
  -PackageFeed artifacts/packages `
  -FixtureRoot ..\aibou-sdk-webgpu `
  -DxcPath C:\VulkanSDK\Bin\dxc.exe -NagaPath ~/.cargo/bin/naga
```

The harness requires PowerShell 7, the .NET 11 SDK, DXC, and the platform's
NativeAOT toolchain. Browser runs additionally require the WebAssembly
workload, Naga, Node.js, Playwright, and a browser with a real WebGPU adapter;
the dedicated workflow installs the browser-side tools.
The runtime identifier defaults to the host architecture and can be overridden
with `-RuntimeIdentifier`; use `-DependencySource` to select a local NuGet cache
or another source for non-Aibou dependencies when nuget.org is unavailable
(for example, `-DependencySource "$env:USERPROFILE\.nuget\packages"` on Windows).

Native players deliberately have no `Content` directory or shader entry list.
They exercise discovery of the external shader-library project and its
generated programs, direct cook, normal and no-build publish,
trimmed and NativeAOT consumers, plus a compiler-isolated replay that resolves
the shader archive from the published pak through the actual RHI. Negative
consumers must report the packaged-graph and SDK analyzer diagnostics; an
unsupported backend must fail cooking. The Windows Vulkan fixture cooks both
D3D12 and Vulkan archives and selects the Vulkan archive for replay. Linux
requires a native Vulkan runner, and browser runs a published WebGPU/WASM game
in Edge and checks pixels rendered by its UI shader.

Use `-SurfaceReplay` for the native installed-SDK surface fixture. It cooks
`SurfaceContent`, then replays its packaged shader archive through the selected
D3D12 or Vulkan RHI with the runtime shader compiler hidden after normal,
no-build, trimmed, and NativeAOT publishes. It also changes only the referenced
M3 helper source. After AOT, it repeats the unchanged normal publish with the
same arguments and requires the default pixel to match; it then edits only the
helper, republishes with those identical arguments, and requires an RGB pixel
change.
Each replay checks the selected packaged profile metadata and verifies that a
missing archive variant fails with the recook diagnostic instead of compiling
at runtime.
Pass `-SurfaceReplayQuick` with `-SurfaceReplay` to run only the normal publish
when iterating locally. The cooked renderer settings explicitly match the
replay's `RendererOptions`; strict archive configuration validation remains
enabled. Its probes compare pigment separation and a tilted normal against a
stock material. The highlight is a matched 5x5 luma average at pixels
78–82/78–82, entirely inside the polished UV quadrant. Stock and glaze both use
base color `(0.8, 0.8, 0.8)`, metallic `1`, and roughness `0.85`; the authored
surface lowers roughness to `0.12`. A separate point-lit pass places a radius-6,
intensity-4 white light at `(0.55, -0.55, 1)` and requires the glaze patch to
gain at least 20 luma. The second Standard material uses all three surface
hooks: a red surface evaluator, a bounded horizontal vertex offset, and a
coverage hole with a `0.5` alpha cutoff. Interior probes check its red pigment,
the hole against the clear background, and displaced geometry beyond the
stock silhouette. The red-pigment check exercises the generated
`Evaluate(authored)` call; cooking and replay compile the combined shader
module, so a duplicate evaluator definition fails before the replay passes.
The hook shader is compiled only for `-SurfaceReplay`; the ordinary native
replay library build excludes it.

Use `-PhysicalAcceptance` for the bounded R1-R8 physical renderer acceptance on
Windows. It selects the installed-SDK surface fixture and preserves R1's
compiler-free HDR captures on each normal, no-build, trimmed, and NativeAOT
publish, including radiance-above-1 checks and environment-scale/exposure
edits with stable pipeline and archive-variant counts. R2 adds a three-receiver
studio rig: a linked rectangular area emitter, a cookie-projected spot with
selective receiver masking and the zero-mask wildcard, and a spot-intensity
edit. It compares pre-exposure HDR `Half` pixels for illumination, cookie
contrast, masking, wildcard delivery, and the physical edit, while requiring
the replay's pipeline and packaged-variant counts to remain stable. The harness
parses and validates each replay JSON and the four-path summary JSON.
Its cooked and runtime renderer profile includes the sky/IBL pass; the existing
surface probes keep sky and IBL intensity at zero, then the physical phase
enables the supplied HDR environment for IBL. R3 enables ray queries only for
this acceptance run, then checks compiler-free CPU tracing and moving-triangle
refit with alpha-cutout coverage. When the active device advertises ray tracing
and refit capability, the same probes require parity from
`Aibou.Rendering.Rays.HardwareRayScene`; otherwise the result JSON records why
hardware ray parity was unavailable. Per-publish report JSON and the verified
four-path summary preserve the CPU/hardware evidence. R4 opts the cooked and
runtime profiles into path tracing, then checks the CPU tracer and, whenever
the active device supports native inline rays, bindless resources, and Shader
Model 6.6 (including D3D12 WARP when it advertises those capabilities), the GPU
tracer using the packaged shader archive. Both trace a bounded opaque
emissive white triangle, save a film checkpoint after one sample, resume to
32 samples per pixel and report positive linear RGB energy. Per-publish GPU energy must agree with CPU energy within
1% in each channel. The four-path summary validates finite numeric energy
for every available tracer and preserves the GPU-unavailable
reason when the device cannot trace rays. R5 also enables the desktop dynamic
lighting resolve in the cooker and the default graph. Each replay replaces
the emission of a translucent plane, checks that a backbuffer pixel switches
from red to green and records both RGB values and the absolute channel delta.
This path uses CPU rays and a packaged compute shader, not hardware ray queries.
R6 checks that the cooked profile and runtime graph include the atmosphere
pass, leaves it inactive through R5, then measures midday and midnight sky
luminance in pre-exposure HDR. Every publish must report finite values and a
day/night ratio above 1.1. See [R6](../../docs/rendering/r6.md) for the
separate native extinction, shadow and temporal tests.
R7 denoises the resumed CPU film and checks display-size HDR readback after
internal resolution drops. R8 switches a front-lit receiver from standard PBR
to a ramp and requires a finite center-channel change. The [R7](../../docs/rendering/r7.md)
and [R8](../../docs/rendering/r8.md) fixtures cover motion and the full preset
sheet separately.
`-SurfaceReplayQuick` is not supported with this mode because trimming and AOT
are required. Run D3D12 and Vulkan separately with distinct fixture roots and a
fresh package feed:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$feed = Join-Path $HOME "aibou-sdk-r1-r2-r3-r4-feed-$runId"
$dependencies = "$HOME\.nuget\packages"
dotnet msbuild tools\Aibou.Packages.proj -t:PackAll `
  -p:Configuration=Release -p:PackageOutputPath=$feed
pwsh -NoProfile -File tests/_packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 -PackageFeed $feed `
  -FixtureRoot (Join-Path $HOME "aibou-sdk-r1-r2-r3-r4-d3d12-$runId") `
  -DependencySource $dependencies -PhysicalAcceptance
pwsh -NoProfile -File tests/_packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend Vulkan -PackageFeed $feed `
  -FixtureRoot (Join-Path $HOME "aibou-sdk-r1-r2-r3-r4-vulkan-$runId") `
  -DependencySource $dependencies -PhysicalAcceptance
```

This acceptance is limited to Windows D3D12 or Vulkan, uses the current
128-by-128 surface fixture, and validates the four native publish forms rather
than the surface fixture's additional incremental-helper edits. D3D12 uses
software-adapter selection; Vulkan must run on a native Vulkan-capable runner.
Shader compilation remains hidden during replay.

During R7/R8 acceptance on Windows ARM64, identical D3D12 WARP runs produced
different R4 fixed-seed film energies. The unchanged R6 normal publish also
reproduced this (481.9375 versus CPU 489.75 in one run). The 1% per-channel
gate remains enforced. A failed path-energy comparison blocks that backend's
full acceptance even when its temporal and material probes pass.

The surface replay also references `M3ShaderLibrary` as a second installed-SDK
project. Its `SurfaceReplayM3Shader` samples the material's `custom0` texture,
combines that pigment with typed `Tint` and `FinishRoughness` parameters
(distinct from the built-in `roughness` slot), and supplies a direct-light
evaluator. Authored parameter defaults are read back without
overrides; generated `Parameters.SetTint` / `SetFinishRoughness` and
`ClearTint` / `ClearFinishRoughness` accessors exercise per-instance overrides
and clearing.
Separate material assets prove serialized `vectors.custom0` and
`custom.custom1` overrides survive the cook and publish.
The same live scene instance switches PBR -> the registered M3 custom surface
-> its original material through `MaterialProfileOverrides`; readbacks require
the PBR pixel to change and both custom-profile and restored pixels to match
the original exactly.
Side-by-side same-material instances must read back as distinct red and blue
pigments, and matched neutral instances must show the scalar roughness
difference in direct light. A neutral M3 instance is compared against an
otherwise matched stock Standard material to catch a missing custom light
response. `SurfaceReplayM3Shader` is the shader class to use when validating
this fixture with Naga. Run the Windows backends separately with distinct
fixture roots and a fresh package feed:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$feed = Join-Path $HOME "aibou-sdk-surface-feed-$runId"
$dependencies = "$HOME\.nuget\packages"
dotnet msbuild tools\Aibou.Packages.proj -t:PackAll `
  -p:Configuration=Release -p:PackageOutputPath=$feed
pwsh -NoProfile -File tests/_packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 -PackageFeed $feed `
  -FixtureRoot (Join-Path $HOME "aibou-sdk-surface-d3d12-$runId") `
  -DependencySource $dependencies -SurfaceReplay
pwsh -NoProfile -File tests/_packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend Vulkan -PackageFeed $feed `
  -FixtureRoot (Join-Path $HOME "aibou-sdk-surface-vulkan-$runId") `
  -DependencySource $dependencies -SurfaceReplay
```

DXC must be on `PATH`, or pass `-DxcPath <path-to-dxc.exe>` to each harness
invocation.

The dedicated workflow uses `windows-latest` for D3D12 WARP and requires
self-hosted `windows/x64/vulkan/native-gpu`, `linux/x64/vulkan`, and
`windows/x64/webgpu` runners for native Vulkan and WebGPU. It does not count
Lavapipe or a software WebGPU adapter as native-platform evidence.

Use `-StandardAcceptance` for the shared non-RT Standard scene on an installed
package. It runs a cooked 128x128 PBR card through the default 3D pass stack,
edits its directional-light intensity, and requires a visible before/after
delta. Native replays use compiler-free RGBA8 back-buffer readback; the
browser replay uses before/after canvas screenshots. Both report the cooked
renderer profile, selected passes, archive size and variants, image delta,
and 60 `host.Tick` CPU-submission samples (mean and p95; GPU completion is
excluded). The browser mode exercises normal, no-build and trimmed publishes.
Native mode runs the normal publish. A missing required Standard pass,
profile mismatch, unavailable capture, or RT-enabled profile is an explicit
rejection, not a fallback to the 2D UI fixture.

The same `Fixtures/StandardScene.cs` is compiled into native and browser
consumers. Supported pairings are Windows/D3D12, Windows/Vulkan, Linux/Vulkan
and browser/WebGPU; the normal platform/backend validation rejects other
pairs. Run native backends serially. Example, with a fresh package feed:

```powershell
$runId = [guid]::NewGuid().ToString('N')
$feed = (Resolve-Path $env:AIBOU_R12_STANDARD_PACKAGE_FEED).Path
pwsh -NoProfile -File tests\_packaged-sdk\Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 -PackageFeed $feed `
  -FixtureRoot (Join-Path $HOME "aibou-r12-standard-d3d12-$runId") `
  -DependencySource "$HOME\.nuget\packages" -DxcPath C:\VulkanSDK\Bin\dxc.exe `
  -StandardAcceptance
```

Repeat using a different fixture root and `-Backend Vulkan`. For WebGPU use
`-Platform browser -Backend WebGPU` and pass `-NagaPath` as well as `-DxcPath`.
The runner writes `artifacts\<platform/backend>\standard-summary.json` under
the fixture root, plus browser screenshots. Do not compare frame-submit
numbers as complete GPU frame times or claim R12 certification from one
backend alone.
