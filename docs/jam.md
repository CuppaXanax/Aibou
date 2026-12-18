# From idea to upload

Use a Windows checkout, PowerShell 7.2+ and .NET 11. Run these commands from the
repository root. Games stay under `demos` so they can reference the engine projects
without a package feed. Commit the generated game folder, not `artifacts`.

```powershell
.\scripts\jam.ps1 new Moonlight
.\scripts\jam.ps1 run Moonlight
```

`new` uses the local `aibou-jam` .NET template without registering it globally.
Use a new name beginning with a letter, then letters, digits or underscores.
Collect stars against XNA CornflowerBlue (`#6495ED`). Move with A/D, the arrow
keys or the left stick. Jump with Space or gamepad A. Click or touch either
half of the screen to jump and hold to move in that direction.

Start in `Game.cs`: `LoadContentAsync` loads the player material once, `Update`
advances gameplay at a fixed step, and `Draw` renders the stage and score.
`GameLoop.cs` keeps jump presses across frames without a simulation step.
Add shared code under `Shared`; leave platform setup in `Windows` and `Web`.

`run` uses `dotnet watch` for C# edits. Try changing the jump speed in `Update`,
then edit `baseColor` in `Content\Player.aiboumat`. The Windows Debug host watches
the source directory and swaps the material at a frame boundary without resetting
the score. The GameApplication sample shares these files under `templates\Jam`.
The Debug web starter fetches the loose material again when the window regains
focus. Serve the updated file at `Content/Player.aiboumat` for the change to appear.
Packaged games omit the development reload services.

Open `demos\Moonlight` as the VS Code workspace with the C# debugger installed.
F5 cooks, builds and launches Windows. **Run Task** offers **Aibou: publish ZIP**
and **Aibou: deploy to itch.io**. F5 itself never uploads.

## Use dotnet new directly

The script uses an isolated template registry. To make all templates in this checkout
available to the normal SDK instead, run:

```powershell
dotnet new install .\templates
dotnet new list aibou
dotnet new aibou-jam -n Moonlight -o demos\Moonlight
```

`aibou-jam` is currently the only template. Future sibling template folders with
`.template.config\template.json` are discovered together. For offline installation,
`dotnet pack templates\Aibou.Templates.csproj -o artifacts\templates` builds one
template package. Pass the resulting `.nupkg` path to `dotnet new install` instead
of the directory. The package contains templates, **not** the engine or the publishing
tools; generate games under `demos` in a matching checkout.

## Content

Put only distributable game files in `Content`. `build`, `run`, `publish` and `deploy`
cook automatically. Run `.\scripts\jam.ps1 cook Moonlight` to check assets alone.
The standalone equivalent is:

```powershell
dotnet run --project tools\Aibou.Cooker -c Release -- cook --source demos\Moonlight\Content --output artifacts\Moonlight\cook --target windows --configuration Release
```

The cook registry validates and cooks supported assets through one content-hash
pipeline. Cache keys include source bytes, cooker version, target, configuration
and dependency object hashes. Cooked objects live at
`artifacts\Moonlight\cook\objects\<sha256>.object`; `cook-manifest.json` maps
logical paths to objects and dependency hashes. The target runtime package is
`artifacts\Moonlight\cook\package\content.pak` plus `manifest.json`; Jam copies
those files verbatim into the app's `Content\` folder. Removed files disappear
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

## Publish locally

```powershell
.\scripts\jam.ps1 run Moonlight -Smoke
.\scripts\jam.ps1 publish Moonlight win-x64
.\scripts\jam.ps1 publish Moonlight win-arm64
.\scripts\jam.ps1 publish Moonlight web
.\scripts\jam.ps1 publish Bellhop win-x64
```

Each invocation creates a fresh unpacked build and replaces `artifacts\<name>\<name>-<target>.zip`
only after success. The script prints the unpacked path. Old staging directories
can be removed when no longer needed.

**Windows:** use a machine that can execute the chosen RID and D3D12 WARP.
DXIL/SPIR-V cooking requires `dxc.exe` on PATH or under `VULKAN_SDK\Bin`.
The player gets the .NET runtime, native dependencies and cooked DXIL, not the SDK.
Publishing currently runs `<name>.exe --smoke --software --capture-shaders` and then
`<name>.exe --smoke --software` using only `shaders.bin`. Existing games can use
`demos\<name>\<name>.csproj` if they implement the same capture and smoke contract
as Bellhop.

**Browser:** install `dotnet workload install wasm-tools`. The bridge build uses
Node/npm (or the BVT fallback) and `npm ci`. The starter is single-threaded,
without Jolt, shared memory or isolation headers. Serve the unpacked directory
over HTTPS or localhost with `application/wasm`; don't open `index.html` as a file.
WebGPU is required. Every web publish currently uses Playwright Core with installed Edge
(`$env:AIBOU_BROWSER = 'chrome'` for installed Chrome) to capture flattened WGSL,
then replay the package in a fresh browser in a cross-origin iframe under a subpath.
WGSL flattening itself is managed code; browser/GPU availability is not required
to produce the archive. The browser remains the validation target for WebGPU
pipeline creation and caches modules by device and source.

## Shader coverage

`jam.ps1 publish` sets `AibouPackagedProject` to the game project name. This enables
`AIBOU_PACKAGED` in that host only. Plain `dotnet run` and `dotnet publish` default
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
real DXC requests while still validating rendered pixels. For WebGPU, run
`jam-browser.mjs <published-directory> --capture-shaders [capture.ahs]`; the
browser performs its ordinary rendering and image checks before exporting the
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

```powershell
.\scripts\jam.ps1 deploy Moonlight web -Itch studio/moonlight
.\scripts\jam.ps1 deploy Moonlight win-x64 -Itch studio/moonlight
.\scripts\jam.ps1 deploy Moonlight win-x64 -SteamAppId 123456 -SteamDepotId 123457 -SteamUser studio_build
```

Replace the example identifiers. `deploy` rebuilds before uploading. Install the
appropriate uploader on PATH and authenticate it separately. Do not put passwords
or API keys in commands, project files or tasks.

* [itch.io](https://itch.io/docs/butler/pushing.html): create the page and log in
  with `butler login`. Channels are `html5`, `windows-x64` and `windows-arm64`.
  Select HTML as the project type, mark the web upload playable in-browser,
  configure the embed and check the draft before making the page public.
* [SteamPipe](https://partner.steamgames.com/doc/sdk/uploading): configure the app,
  depot, access and launch executable first. Use the Steamworks content builder's
  SteamCMD with an authenticated build account. The generated VDF maps the build
  folder to one depot. The command uploads a build; it does **not** set a live
  branch or release the store page.

Keep packaging downstream of the staged build. [DotnetPackaging](https://github.com/SuperJMN/DotnetPackaging)
is an optional future MSIX/installer step, not required for portable ZIPs.
Xbox needs a separate platform host, GDK packaging, identity and device validation
after [partner onboarding](https://docs.xbox.com/home/onboarding); a Windows ZIP
or generic MSIX is not an Xbox build.
