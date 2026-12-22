# ADR-0028: Package-first game toolchain

## Status

Accepted. [ADR-0034](ADR-0034-shader-contracts-and-packaged-execution.md)
amends the shader discovery, backend selection and archive ownership decisions.
The OS-to-format mapping below describes the original defaults, not a restriction
to one graphics backend per operating system.

## Context

The existing jam workflow shells out to PowerShell and Node from an engine
checkout. That makes templates unsuitable for standalone game repositories and
couples game builds to engine source layout and developer-installed DXC.

## Decision

Ship engine libraries, an `Aibou.Sdk` MSBuild project SDK, templates and the
`aibou` .NET tool as NuGet packages. The SDK package includes the framework-
dependent cooker publish output, including any managed/native dependencies;
the cooker is not a second dotnet tool. SDK targets cook content incrementally
and copy the cooker's complete package directory to output/publish. Windows
targets are self-contained for `win-x64` and `win-arm64`, Linux RIDs cook for
`linux`, and the browser host uses `browser-wasm`.

Pin SDK 11.0.101 and permit `latestFeature` roll-forward to receive fixes within
that SDK feature band without silently changing feature or major versions.
Reference `Microsoft.Direct3D.DXC` from the `Aibou.Sdk` props as a private,
build-time-only package rather than redistributing Microsoft's binaries inside
`Aibou.Sdk`; the game's own restore fetches it. The SDK stages it into development build output but never into publish
output; the D3D12 runtime package does not contain compiler binaries.
The SDK passes its DXC path to the content cooker. Windows and Linux content
cooks emit DXIL and SPIR-V respectively; web cooking emits WGSL without DXC.
Missing DXC fails the cook with the SDK tool path and restore guidance.

Pack WebGPU and Web Audio JavaScript as Static Web Assets, not `contentFiles`.
The generated static-web-assets package metadata lets the WebAssembly SDK
include them in its publish manifest at
`wwwroot\_content\<PackageId>\...`; the template imports those package URLs.

Keep strict browser smoke tests, deployment and serving in the `aibou` tool.
Drive installed Edge/Chrome through its local Chrome DevTools Protocol and
source-generated JSON, avoiding a separate browser driver package. Shader
variants are cooked from a source-generated JSON configuration and discovered
material content as part of the content cook. The AHS1 archive is an ordinary
cooked object at `Shaders/shaders.bin` in the shared content package. Windows publish runs
one strict engine-owned verify pass on a software adapter; optional
`--expect-pixel RRGGBBAA` compares its first readback pixel. Web publish runs
one strict CDP smoke pass.
Neither path captures shaders or stages DXC in the payload. Deployment uses
butler or SteamCMD and stores no credentials.

The browser smoke command accepts an already-published `wwwroot` and a
`standard` or `production` mode. Production mode verifies startup in a
non-isolated embedded iframe, an empty status element, useful 2D canvas
readback (at least six distinct byte values across 96×64 pixels), and the
absence of page/console errors. CI publishes the generated
template's Windows and browser hosts through the restored `aibou` tool, so the
web template is part of compile coverage. The legacy jam PowerShell and
Playwright scripts are removed.

The shader configuration is an explicit source-generated cook DTO rather than
serialized `RendererOptions`; unknown fields fail with source diagnostics.
Archives record a canonical fingerprint of shader-relevant renderer settings
and declared capability tiers. Runtime renderer creation checks the settings
and active device tier against that metadata before shader use. The content
cooker supplies resolved material/source dependencies to the aggregate shader
cook, and its cache key includes the DXC binary identity.

## Consequences

Games can be generated and built anywhere using normal NuGet restore and
`dotnet` commands. Local package development uses `artifacts\packages` as an
ordinary NuGet source. Tool commands own orchestration that does not fit MSBuild.
The compiled TypeScript bridge JavaScript is committed; engine builds rebuild it
only with `-p:AibouBuildTypeScript=true`, and CI verifies it is fresh, so
neither engine nor game builds require Node. Packaged players carry no shader
compiler, and `aibou publish` does not stage DXC in the payload.

The optional `AIBOU_STARTER_REPORT` timing, screenshot and color-sampling
artifact was specific to the removed Node runner and had no consumer beyond
that CI artifact upload. It is not a publish contract; the engine's renderer
run check now verifies readback and overflow, with an optional exact-pixel
assertion, while the production browser smoke continues to verify raster
coverage. Noisy browser timing artifacts remain dropped.

The toolchain has more first-party packages and a defined package-consumer
contract; package metadata, SDK targets and cooker output layout must therefore
be verified together before release. Shader capability tiers must cover the
hardware combinations the runtime can select; WARP and browser smoke results do
not stand in for mesh-shader or ray-tracing coverage.

For in-repository games, `tools\_build\Aibou.Source.props` and
`tools\_build\Aibou.Source.targets` import these same SDK targets while adding a
non-referenced project dependency on `tools\Aibou.Cooker`. They resolve its
actual `GetTargetPath` after removing game RID/publish properties, keeping the
cooker a framework-dependent `net11.0` host build, and resolve DXC from the
restored `Microsoft.Direct3D.DXC` package. `AibouCookerPath` remains
overridable; the package default is the SDK's `tools\cooker` payload.
