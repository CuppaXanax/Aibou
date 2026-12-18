# ADR-0028: Package-first game toolchain

## Status

Proposed

## Context

The existing jam workflow shells out to PowerShell and Node from an engine
checkout. That makes templates unsuitable for standalone game repositories and
couples game builds to engine source layout and developer-installed DXC.

## Decision

Ship engine libraries, an `Aibou.Sdk` MSBuild project SDK, cooker, templates and
the `aibou` .NET tool as NuGet packages. SDK targets cook content incrementally
and copy the cooker's complete package directory to output/publish. Windows
targets are self-contained for `win-x64` and `win-arm64`; the browser host uses
`browser-wasm`. Ship generated TypeScript bridge JavaScript in the WebGPU and
Web Audio packages, so game projects need neither Node nor a source checkout.

Pin SDK 11.0.101 and permit `latestFeature` roll-forward to receive fixes within
that SDK feature band without silently changing feature or major versions.
Use `Microsoft.Direct3D.DXC` for the packaged compiler executable and native
libraries, with a checkout-only `VULKAN_SDK`/PATH fallback for engine
development.

Keep browser automation, capture-and-replay smoke tests, deployment and serving
in the `aibou` tool. Drive installed Edge/Chrome through its local Chrome
DevTools Protocol and source-generated JSON, avoiding a separate browser driver
package. Capture remains separate from build targets while shader
variants move to cook time. Deployment uses butler or SteamCMD and stores no
credentials.

## Consequences

Games can be generated and built anywhere using normal NuGet restore and
`dotnet` commands. Local package development uses `artifacts\packages` as an
ordinary NuGet source. Tool commands own orchestration that does not fit MSBuild.
Engine package production still builds the TypeScript bridges, but downstream
game builds consume their prebuilt JavaScript.

The toolchain has more first-party packages and a defined package-consumer
contract; package metadata, SDK targets and cooker output layout must therefore
be verified together before release.
