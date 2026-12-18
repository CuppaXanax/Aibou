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

DXC is carried by `Aibou.Sdk` as a build-time-only tool. The content cooker
uses the SDK's compiler to generate DXIL or SPIR-V archives; DXC is never needed
or included in a published payload. Normal development builds may stage the SDK
compiler beside the output for local runtime shader development. Engine
developers can set `AIBOU_DXC_PATH` for direct cooker use.

The WebGPU and Web Audio bridge modules are packaged as static web assets. The
WebAssembly SDK publishes them under `wwwroot\_content\<PackageId>\`, including
their relative JS module imports. Cooked content for browser projects is
placed under `wwwroot\Content\` (fetched as `./Content/content.pak`); other
targets use `Content\` beside the executable.

The SDK defaults `LangVersion=latest`, `Nullable=enable` and
`ImplicitUsings=enable` (override them in the project file), and enables
unsafe code and WebAssembly AOT for `Microsoft.NET.Sdk.WebAssembly` projects.

## Content cooking

Put distributable source assets in `Content`. The SDK includes
`Content\**\*` as content items and invokes the packaged cooker incrementally
during build. Cooked files are copied verbatim from the cooker's
`<output>\package\` directory into the app's output or publish `Content\`
directory. A clean no-op build skips cooking; changing or adding an input
rebuilds the package.

The MSBuild integration calls this cooker contract:

```text
Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>] [--dxc <path>]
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
logical paths to objects and dependency hashes. The target runtime package is
`<output>\package\content.pak` plus `manifest.json`. Removed files disappear
from the next package. Duplicate paths, missing or mistyped references, cycles, and malformed supported
assets fail the cook. Reference validation aggregates issues in one run and reports
canonical MSBuild diagnostics: AIBOU1001 missing reference, AIBOU1002 wrong asset
kind, AIBOU1003 dependency cycle, AIBOU1004 invalid source, AIBOU1005 no cooker
registered, and AIBOU1099 other cook or I/O failures. JSON diagnostics include
line/column when available. Levels and prefabs drop their final
`.json` and become binary.

The package uses a trailing index with a per-entry log2 alignment byte. Payloads
default to 16-byte alignment; a cooker can request a larger power of two, such as
4 KiB for future direct GPU uploads. The archive is mapped once and sliced, so
per-entry 64 KiB padding is wasteful and does not improve view alignment. Each
entry records its codec and raw SHA-256. Reads stream through registered codecs
and verify the uncompressed hash by default. Trusted callers may opt out with
`OpenReadStream(path, verifyHash: false)` only after validating the package through
another trusted channel.

`Aibou.Content` implements `None`; `Aibou.Content.Compression` supplies
Zstandard/LZ4. The cooker and Jam Windows host reference and register it. Web
does not reference that assembly because the configured feed lacks browser-wasm
codec packages, so web pak entries use `None`; configure Brotli, gzip, or
Zstandard HTTP `Content-Encoding` at the CDN/server. Opening a compressed entry
without a registered codec fails with the codec name and package to reference.
Browser-side per-entry decompression remains a known gap until a compatible codec
provider is available.
Both packaged hosts mount the pack. In `LoadContentAsync`, use
`await content.LoadTextureAsync(root + "Art/hero.png")` during initialization,
not per frame. `root` is `pak://` in packaged builds and empty for loose files.
For additional loose web assets, fetch and stage them like the player material.
Use `pak://Start.aiboulvl` for the example level. Paths inside archives use `/`.

Images, GLB, VRM, PMX and PCM16 WAV are validated, then stored as source bytes,
not GPU-ready data. Export text glTF to GLB first. Ogg validation checks the header
only; use PCM16 WAV with `IAudioDevice`. Other files are not included unless a
cooker is registered. Wave 2 will replace passthrough cookers with target-specific
texture, mesh and audio formats and can extend packaging to CDN layouts. The web
starter currently downloads the whole pack alongside the runtime; keep it small.
This isn't a range-streaming asset server.

## Check prerequisites and publish

```text
dotnet tool run aibou -- doctor
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-x64
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-arm64
dotnet tool run aibou -- publish --project Web\Web.csproj --rid browser-wasm
```

Windows publish is self-contained and Native AOT. The tool builds to a fresh
staging folder, runs one strict `--smoke --software` pass against the cooked
shader archive, then writes a ZIP. A missing variant fails that pass with the
shader coverage diagnostic; the smoke device does not compile or capture
variants.

The browser target requires `dotnet workload install wasm-tools`, a current
Edge or Chrome with WebGPU enabled, and an HTTPS or localhost origin. Publish
builds the host, runs one strict browser smoke pass over the Chrome DevTools
Protocol using the installed Edge/Chrome executable, and writes the ZIP. The
pass loads the cooked WGSL archive from the package and fails on a missing
variant. It does not use Node.js, npm, Playwright or `jam-browser.mjs`.

Serve a browser build with correct WebAssembly and package MIME types:

```text
dotnet tool run aibou -- serve artifacts\publish\browser-wasm\wwwroot
```

The server binds to loopback only. Use `--port 8081` to choose another port.

## Shader coverage

Publishing sets `AibouPackagedProject` to the game project name (the SDK does this
when `IsPublishing` is true). This enables `AIBOU_PACKAGED` in that host only. Plain `dotnet run` and `dotnet publish` default
to development compilers, regardless of files in the output directory.

The package contract is **a declared shader set**, not the variants observed on
the smoke device. Every content cook discovers `.aiboumat` materials and emits an
ordinary cooked object at the fixed logical path `Shaders/shaders.bin` inside
`Content/content.pak`. Its AHS1 format is `dxil` for Windows, `spirv` for Linux,
and `wgsl` for web. DXIL and SPIR-V compile with DXC from the restored
`Aibou.Sdk` package; if it is missing, cooking fails with the SDK tool path and
restore guidance. WGSL is preprocessed and flattened during cooking; the browser
still validates the generated module and creates actual GPU pipelines.

The jam template's zero-configuration defaults cook its `Aibou/Unlit` material
and renderer-owned built-ins. Add `Content\Shaders.aiboushaders` when the game
uses other renderer options or dynamic shader requests. Its source-generated
JSON schema has an explicit `renderer` DTO (for example
`useDefault3DPasses`, `enableSky`, and `enableSsao`), optional `tiers`,
`sourceOverrides`, `extraPipelineVariants`, `extraShaderVariants`, and
`extraRequests`. Unknown fields are errors; this schema is deliberately
independent of the runtime `RendererOptions` type. Material names in extras are
content-relative source paths, such as `Player.aiboumat`. Extra compiler
requests provide separate `hlslSource`/`hlslSourceFile` and
`wgslSource`/`wgslSourceFile` fields so the same asset can cook every target.
Referenced source files and all materials are cook dependencies; changing any
of them or the DXC tool invalidates the archive. Invalid configuration reports
the asset path and AIBOU diagnostic line and column.

For example, set `"renderer": { "useDefault3DPasses": true }` to cook the
standard 3D renderer's pass plan. The configuration must match the runtime
renderer settings. The default native capability tiers include all eight
combinations of mesh shaders, ray tracing and Shader Model 6.6; WebGPU defaults
to its single capability tier. If `tiers` is supplied, native configurations
must still enumerate all eight combinations. This is deliberate: WARP may not
select mesh-shader or ray-tracing paths, but a real adapter can. Do not infer
archive completeness from the smoke device. Ray-tracing shader requests are
only emitted when enabled in `renderer` options and selected by a tier.
The archive records canonical shader-relevant renderer settings and tier
coverage. Renderer startup compares these settings with the game's actual
options and checks that the active device is covered; on drift it fails before
shader use and names the option and configuration asset to edit.

Windows publish runs exactly one strict `--smoke --software` pass; web publish
runs the existing strict CDP browser smoke. Both load the cooked archive from
the package with no compiler fallback. A missing variant fails immediately
with a `Shader coverage failed` diagnostic listing the requested identity and
the configuration fix. Publish neither captures shaders nor stages DXC into
the payload.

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
