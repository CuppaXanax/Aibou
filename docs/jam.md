# Make and publish a game

Aibou games are ordinary .NET projects. The template, engine packages, MSBuild
SDK, cooker and `aibou` tool are installed from NuGet; a game does not need an
Aibou checkout, Node.js or PowerShell.

## Install and generate

Install .NET SDK 11.0.101 or a later 11.0 feature band. The repository pins
11.0.101 with `rollForward: latestFeature`: fixes within the selected feature
band are allowed, while a future feature band or major SDK cannot silently
change the project toolchain.

For local engine development, build the packages once. The repository
`NuGet.Config` adds the local folder feed and inherits the developer's
user/machine sources:

```text
dotnet msbuild tools\Aibou.Packages.proj -t:PackAll
```

This writes packages to `artifacts\packages`. A generated project has no
repository-specific NuGet configuration. To use the workspace packages from an
external game folder, add the source to that game's config:

```text
dotnet nuget add source "C:\path\to\aibou\artifacts\packages" --name AibouWorkspace
```

To consume released packages instead, no local source is required. Install the
template package and create a game anywhere:

```text
dotnet new install Aibou.Templates
dotnet new aibou-jam -n Moonlight -o C:\Games\Moonlight
cd C:\Games\Moonlight
dotnet tool restore
dotnet restore
dotnet build Windows\Moonlight.csproj -c Debug
dotnet run --project Windows\Moonlight.csproj -c Debug
```

With the local feed, install the template `.nupkg` from `artifacts\packages` directly:

```text
dotnet new install C:\path\to\aibou\artifacts\packages\Aibou.Templates.<version>.nupkg
```

`dotnet tool restore` installs the manifest-pinned `aibou` tool. The cooker is
bundled with `Aibou.Sdk`; generated projects do not install a second tool.
NuGet inherits the configured user/machine sources. Add the local folder source
above when using workspace packages.

## Edit and run

Start in `Game.cs`. `LoadContentAsync` loads the player material once, `Update`
advances gameplay at a fixed step, and `Draw` renders the stage and score.
`GameLoop.cs` keeps jump presses across frames without a simulation step.
Windows and Web hosts are separate projects, with shared gameplay code and
content at the game root.

Open the generated game folder in VS Code with the C# debugger installed.
F5 builds the Windows project with `dotnet build` and launches it; the task does
not invoke a shell script. For a headless one-frame run:

```text
dotnet run --project Windows\Moonlight.csproj -c Debug -- --headless
```

DXC is carried by `Aibou.Sdk` as a build-time-only tool. Normal game builds
stage it beside the development output, but publish never includes it. The
`aibou publish` shader-capture pass stages the SDK's DXC into the payload only
for that run and deletes it before packaging the ZIP. Engine
developers can use an explicit `AIBOU_DXC_PATH`, `VULKAN_SDK`, or `PATH`
fallback from the checkout.

The WebGPU, Web Audio and Web Platform bridge modules are packaged as static web
assets. The WebAssembly SDK publishes them under
`wwwroot\_content\<PackageId>\`, including their relative JS module imports.
Cooked content for browser projects is placed under `wwwroot\Content\`; other
targets use `Content\` beside the executable.

The SDK defaults `LangVersion=latest`, `Nullable=enable` and
`ImplicitUsings=enable` (override them in the project file), and enables
unsafe code and WebAssembly AOT for `Microsoft.NET.Sdk.WebAssembly` projects.

## Content cooking

Put distributable source assets in `Content`. The SDK includes
`Content\**\*` as content items and invokes the packaged cooker incrementally
during build. The SDK copies the complete cooker's `<output>\package\` tree
into the app's output or publish `Content\` directory, including nested paks
and precompressed web bundles. A clean no-op build skips cooking; changing or
adding an input rebuilds the package.

The MSBuild integration calls this cooker contract:

```text
Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>]
```

Exit codes are 0 for success, 1 for cook errors and 2 for usage errors. Errors
use `file(line,col): error AIBOU####: msg`. Browser builds pass `--target web`;
the web runtime does not decode Zstandard entries, so the web cook target owns
the appropriate compression policy. Runtime content is the complete directory
at `<output>\package\`, not an individual cooker file.

The cook registry validates and cooks supported assets through one content-hash
pipeline. Cache keys include source bytes, cooker version, target, configuration
and dependency object hashes. Cooked objects live at
`<output>\objects\<sha256>.object`; `cook-manifest.json` maps
logical paths to objects and dependency hashes. Packaging consumes the cooked
objects separately and writes a target-specific layout under
`<output>\package\`. Removed files disappear from the next package. Duplicate
paths, missing or mistyped references, cycles, and malformed supported assets
fail the cook. Reference validation aggregates issues in one run and reports
canonical MSBuild diagnostics: AIBOU1001 missing reference, AIBOU1002 wrong asset
kind, AIBOU1003 dependency cycle, AIBOU1004 invalid source, AIBOU1005 no cooker
registered, and AIBOU1099 other cook or I/O failures. JSON diagnostics include
line/column when available. Levels and prefabs drop their final
`.json` and become binary.

Desktop and Steam packages contain `manifest.json`, `shared.pak` and
`levels\<level-id>.pak`. A level ID is the first 16 lowercase hex digits of
SHA-256 over its normalized `LevelStreamingManifest` URI. Assets reachable
from exactly one level (including its dependencies) go in that level's pak;
multi-level dependencies and assets not owned by a streamed level go in
`shared.pak`. `.aiboustrm.json` manifests are validated and cooked as graph
assets, with references to their level URIs; missing levels fail with
AIBOU1001 and a source location. Paks and their entries are emitted in stable ordinal order, so
an isolated content change updates its owning pak while other paks remain byte
identical. Variable-size edits can move later entries within the changed pak.
The runtime `MultiPakContentProvider` mounts this layout from the package
manifest.

Web packages contain a small non-hashed `manifest.json` and
`bundles\<pak-sha256>.pak`. Bundles use codec `None`; each asset maps to one
bundle and each streaming level URI maps to its own bundle plus `shared` when
needed. The cooked streaming manifests are present in the shared bundle.
`LevelStreamer` calls `PrefetchLevelAsync(levelUri)` before preparing a cell
and `ReleaseLevel(levelUri)` when it unloads; the web provider pins shared and
per-level bundles by reference count. Desktop's mounted provider implements
the same calls as no-ops. Web bundles are fetched through the Web Platform
bridge and retained in Cache Storage. Hash mismatches discard the cached
response and retry the network once. Loading a new manifest prunes cache
entries it no longer references. A changed bundle gets a new immutable
filename, so unchanged bundles remain reusable; fetch does not force
revalidation for immutable URLs. The cooker
also writes `.br` and `.gz` transport variants; `aibou serve` and a CDN should
negotiate `Accept-Encoding`, send `Content-Encoding` and `Vary:
Accept-Encoding`, give hash-named bundles a one-year immutable cache policy,
and revalidate `manifest.json` on each load.

The package uses a trailing index with a per-entry log2 alignment byte. Payloads
default to 16-byte alignment; a cooker can request a larger power of two, such
as 4 KiB for future direct GPU uploads. Each entry records its codec and raw
SHA-256. Reads stream through registered codecs and verify the uncompressed
hash by default. Trusted callers may opt out with
`OpenReadStream(path, verifyHash: false)` only after validating the package through
another trusted channel.

`Aibou.Content` implements `None`; `Aibou.Content.Compression` supplies
Zstandard/LZ4. The cooker and Jam Windows host reference and register it. Web
does not reference that assembly, so web pak entries use `None` and HTTP
`Content-Encoding` handles transfer compression. Do not rely on
`DecompressionStream("brotli")`: as recorded in ADR-0004 from the WHATWG
standard and MDN browser compatibility data, Brotli support is not available in
Chrome or Edge, although Firefox 147 and Safari 18.4 support it.
Both packaged hosts mount their content source. In `LoadContentAsync`, use
`await content.LoadTextureAsync(root + "Art/hero.png")` during initialization,
not per frame. `root` is `pak://` in packaged builds and empty for loose files.
The desktop provider searches mounted paks; the web provider resolves the
manifest's asset-to-bundle map and loads bundles on demand. Paths inside paks
use `/`. The Cache Storage fetch bridge is AOT-safe and adds no Node dependency
to game builds.

Images, GLB, VRM, PMX and PCM16 WAV are validated, then stored as source bytes,
not GPU-ready data. Export text glTF to GLB first. Ogg validation checks the header
only; use PCM16 WAV with `IAudioDevice`. Other files are not included unless a
cooker is registered. Wave 2 will replace passthrough cookers with target-specific
texture, mesh and audio formats. Web levels load only their assigned bundle and
shared dependencies.

## Check prerequisites and publish

```text
dotnet tool run aibou -- doctor
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-x64
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-arm64
dotnet tool run aibou -- publish --project Web\Web.csproj --rid browser-wasm
```

Windows publish is self-contained and Native AOT. The tool builds to a fresh
staging folder, runs the shader-capture smoke pass, verifies `shaders.bin`,
runs a second strict smoke pass without capture, then writes a ZIP. Cook-time
shader variants are replacing runtime capture in a parallel workstream; this
capture step is isolated in `aibou publish` and can become a verification step
without changing MSBuild.

The browser target requires `dotnet workload install wasm-tools`, a current
Edge or Chrome with WebGPU enabled, and an HTTPS or localhost origin. Publish
builds the host, runs browser capture and strict smoke passes over the Chrome
DevTools Protocol using the installed Edge/Chrome executable, and writes the
shader archive and ZIP. It does not use Node.js, npm, Playwright or
`jam-browser.mjs`.

Serve a browser build with correct WebAssembly/package MIME types and negotiated
precompressed bundles:

```text
dotnet tool run aibou -- serve artifacts\publish\browser-wasm\wwwroot
```

The server binds to loopback only. Use `--port 8081` to choose another port.

## Shader coverage

Publishing sets `AibouPackagedProject` to the game project name (the SDK does this
when `IsPublishing` is true). This enables `AIBOU_PACKAGED` in that host only. Plain `dotnet run` and `dotnet publish` default
to development compilers, regardless of files in the output directory.

The package contract is **a declared shader set**, not the shaders observed in one
smoke run. The game declares its registered `ShaderAsset`s and material content;
`ShaderSetMaterial.FromMaterial` uses the renderer's public
`MaterialShaderMapping` for shading model, feature and render-state derivation.
`ShaderSet.ForRenderer(shaders, materials, options, tiers, target)` derives material
passes and built-in compiler requests from `RendererOptions` and named capability
tiers. The same renderer-owned pass plan decides which default passes are composed.
For standard 3D options, pass the backend's `IShaderGraphEmitter` to
`ShaderSet.ForRenderer`; the cooked generated scene requests must use the same
emitter and source overrides as the runtime.
`ShaderSet.EnumeratePipelineVariants()` expands the material × pass × supported-tier
cross product, normalizes features with the runtime `ShaderPermutationKey` rules,
and returns a stable ordered set.

Declare both fallback and hardware capability tiers. For example, a tier with
mesh shaders and Shader Model 6.6 includes `MeshletForward` even when WARP does
not select it. Ray-tracing requirements are included only when the tier enables
ray tracing and the corresponding renderer options are on. Use
`ShaderSetExtraPipelineVariant`, `ShaderSetExtraShaderVariant` or
`ShaderSetExtraRequest` only for genuinely dynamic shader paths that cannot be
derived from material content or renderer options. Passes inserted manually into
a custom render graph (for example `VirtualizedGeometryPass`, which is not selected
by `RendererOptions`) must declare their direct requests as extras.

The build-time-only `Aibou.Shaders.Cooker` library exposes
`ShaderSetCooker.Cook(shaderSet, format, target, sources, compiler) -> byte[]`.
Call it once per backend with that backend's existing `IShaderCompiler`: use
`("dxil", RhiShaderTarget.Hlsl6_6, DxcShaderCompiler)`,
`("spirv", RhiShaderTarget.Hlsl6_6, SpirvDxcShaderCompiler)`, or
`("wgsl", RhiShaderTarget.Wgsl, PrecompiledWgslShaderCompiler)`. DXIL and SPIR-V
need DXC; WGSL is preprocessed/flattened and UTF-8 encoded by the managed
`ShaderPreprocessor`/`PrecompiledWgslShaderCompiler`, with no browser required for
cooking. The browser still validates WGSL and creates actual GPU pipelines. The
library depends on `Aibou.Rendering`, `Aibou.Rhi` and `Aibou.Content`, not on
`Aibou.Cooker`; it is not referenced by player projects. The returned bytes use
the existing AHS1 backend archive and deterministic manifest/module ordering.
The host currently expects `shaders.bin` for DXIL and WGSL, and
`shaders-spirv.bin` for Vulkan.

Capture the development run with the normal smoke checks enabled:
`<name>.exe --smoke --software --capture-shaders [capture.ahs]`. It records the
real DXC requests while still validating rendered pixels. For WebGPU, `aibou publish`
drives the browser capture over the Chrome DevTools Protocol; the browser performs its ordinary rendering and image checks before exporting the
captured WGSL archive. The optional path defaults to `shaders.bin`.

The tool/SDK compares that capture with the cooked backend archive via
`ShaderVariantCoverage.VerifyCoverage(captureArchive, cookedArchive)`. It compares
only sorted AHS1 manifest identities and throws one actionable error containing
every requested-but-uncooked identity; the comparison itself needs no GPU. The
final packaged smoke run uses strict `ShaderVariantArchive.Open` with no compiler
fallback, so missing packaged shaders still fail immediately. Runtime frame
dispatch has no special verification path and renders identically in capture and
packaged runs.

## Deploy explicitly

```text
dotnet tool run aibou -- deploy itch --project Web\Web.csproj --rid browser-wasm --itch studio/moonlight
dotnet tool run aibou -- deploy itch --project Windows\Moonlight.csproj --rid win-x64 --itch studio/moonlight
dotnet tool run aibou -- deploy steam --project Windows\Moonlight.csproj --rid win-x64 --app-id 123456 --depot-id 123457 --steam-user studio_build
```

Install and authenticate butler or SteamCMD separately. itch channels are
`html5`, `windows-x64` and `windows-arm64`. Steam deploy generates a SteamPipe
VDF and stages a build only; it does not set a live branch. Passwords and
credentials are never written to the project, manifest, VDF or command-line
configuration.

## Legacy script

`scripts\jam.ps1` and `scripts\jam-browser.mjs` remain for existing checkout
users during migration. They are legacy and will be removed in a later wave.
New games should use the template, NuGet packages, SDK and `aibou` commands.
