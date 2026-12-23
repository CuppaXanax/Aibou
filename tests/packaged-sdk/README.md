# Installed shader SDK package gate

`Invoke-PackagedSdkTests.ps1` consumes the `.nupkg` feed produced by
`tools\Aibou.Packages.proj`, installs `Aibou.Tool`, and restores `Aibou.Sdk`
into a package cache outside the checkout. Its generated consumer projects and
published outputs also live under `FixtureRoot`, which must be outside the
checkout.

Examples:

```powershell
pwsh -NoProfile -File tests/packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform windows -Backend D3D12 `
  -PackageFeed artifacts/packages `
  -FixtureRoot ..\aibou-sdk-d3d12 `
  -DxcPath C:\VulkanSDK\Bin\dxc.exe

pwsh -NoProfile -File tests/packaged-sdk/Invoke-PackagedSdkTests.ps1 `
  -Platform linux -Backend Vulkan `
  -PackageFeed artifacts/packages `
  -FixtureRoot ../aibou-sdk-linux-vulkan `
  -DxcPath /opt/vulkan-sdk/bin/dxc -NagaPath ~/.cargo/bin/naga

pwsh -NoProfile -File tests/packaged-sdk/Invoke-PackagedSdkTests.ps1 `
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

The dedicated workflow uses `windows-latest` for D3D12 WARP and requires
self-hosted `windows/x64/vulkan/native-gpu`, `linux/x64/vulkan`, and
`windows/x64/webgpu` runners for native Vulkan and WebGPU. It does not count
Lavapipe or a software WebGPU adapter as native-platform evidence.
