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
not invoke a shell script. For a fixed-frame offscreen run:

```text
dotnet run --project Windows\Moonlight.csproj -c Debug -- --aibou-run verify --aibou-software
```

The engine consumes reserved `--aibou-*` arguments before game code sees them.
`--aibou-run verify` renders three fixed-delta frames and runs registered
`IAibouRunCheck`s. Add `--aibou-frames <1..10000>`,
`--aibou-expect-pixel RRGGBBAA`, or `--aibou-result <path>` as needed;
`--aibou-software` requests a software adapter. These options require verify
mode. Normal runs use the engine-owned real-time loop; no environment-variable
form is supported.

For desktop code Hot Reload and Debug content hot reload:

```text
dotnet tool run aibou -- watch --project Windows\Moonlight.csproj
```

Ctrl+C stops the desktop watched process. For the browser host, use
`aibou watch --project Web\Web.csproj --port 8081`. The tool serves on loopback,
rebuilds after game or content changes and reloads the open browser tab. Build
errors arrive as `build-error` events and appear in an overlay while the last
successful build keeps serving.

DXC is a build-time-only tool. `Aibou.Sdk` adds a private reference to
Microsoft's `Microsoft.Direct3D.DXC` package, so `dotnet restore` fetches it;
Aibou does not redistribute the compiler. The content cooker uses it to generate
DXIL or SPIR-V archives; DXC is never needed or included in a published payload.
Normal development builds may stage the compiler beside the output for local
runtime shader development. Engine
developers can set `AIBOU_DXC_PATH` for direct cooker use.

Audio packages and namespaces identify the backend. Use `Aibou.Audio.XAudio2`
with `UseXAudio2()` on Windows, `Aibou.Audio.Sdl3` with `UseSdl3Audio()` on
Linux, or `Aibou.Audio.WebAudio` with `UseWebAudio(new BrowserWebAudioBridge())`
in the browser. Game code can depend on `IAudioDevice` from `Aibou.Audio`.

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

Use the tool for an explicit cook without building the game:

```text
dotnet tool run aibou -- cook --project Windows\Moonlight.csproj --configuration Debug
dotnet tool run aibou -- cook --project Windows\Moonlight.csproj --rid win-x64 --force
```

`aibou cook` invokes the SDK's `AibouCookContent` target and prints its package
directory. `--force` removes that target's `.cook.stamp` before invoking MSBuild.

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
staging folder, then runs the packaged host with
`--aibou-run verify --aibou-software` for three frames before writing a ZIP.
The renderer check waits for GPU work, reads back the first pixel, and fails
on dropped draws or overlay quads. A missing shader variant fails with its
shader coverage diagnostic; the software device does not compile or capture
variants. Use `--expect-pixel 6495EDFF` to require an exact native first pixel.
The verify result JSON is temporary publish output and includes the checks,
frame count, duration and error, if any.

The browser target requires `dotnet workload install wasm-tools`, a current
Edge or Chrome with WebGPU enabled, and an HTTPS or localhost origin. WebGPU
cooking also requires Naga on the build machine (`cargo install naga-cli
--version 31.0.1 --locked`). Put `naga` on `PATH` or pass
`-p:AibouNagaExecutable=<absolute path>` to MSBuild. The cooker rejects
invalid WGSL before packaging; players don't need Naga. Publish
builds the host, runs one strict browser smoke pass over the Chrome DevTools
Protocol using the installed Edge/Chrome executable, and writes the ZIP. The
pass loads the cooked WGSL archive from the package and fails on a missing
variant. It does not use Node.js, npm or Playwright for browser smoke.

To smoke an already-published browser output without republishing it, pass its
`wwwroot` directory to the tool. Production mode checks the app in a
non-isolated cross-origin iframe, requires an empty `#status`, verifies at least
six distinct byte values in a 96×64 2D canvas readback, and fails on page or
console errors:

```text
dotnet tool run aibou -- browser smoke artifacts\publish\browser-wasm\wwwroot --mode production
```

The default `standard` mode additionally exercises startup input, canvas resize
and packaged content requests.

Serve a browser build with correct WebAssembly/package MIME types and negotiated
precompressed bundles:

```text
dotnet tool run aibou -- serve artifacts\publish\browser-wasm\wwwroot
```

The server binds to loopback only. Use `--port 8081` to choose another port.

Jam enables WebAssembly threads in Debug. `aibou watch` reads `WasmEnableThreads`
after each build and supplies isolation headers for threaded builds. This makes
managed workers available; it does not move the game loop off the browser thread.
Release defaults to single-threaded WebAssembly for hosts that embed games
without isolation. For an isolated deployment, publish and smoke it with:

```text
dotnet publish Web\Web.csproj -c Release -p:WasmEnableThreads=true -p:AibouThreadSmoke=true -p:AibouPackagedProject=Web -o artifacts\jam-threaded
dotnet tool run aibou -- browser smoke artifacts\jam-threaded\wwwroot --mode threaded
dotnet tool run aibou -- serve artifacts\jam-threaded\wwwroot --cross-origin-isolated
```

Threaded WebAssembly requires a secure, cross-origin-isolated page. The opt-in
serve flag adds `Cross-Origin-Opener-Policy: same-origin` and
`Cross-Origin-Embedder-Policy: require-corp`; it is off by default because these
headers change embedding behavior. Configure the same response headers on a
production static host when deploying a threaded build. Same-origin game assets
are supported; cross-origin resources must be compatible with COEP. The browser
startup requests a bounded worker pool. `AibouThreadSmoke` adds a smoke-only
managed `Task.Run` probe; threaded smoke fails unless it observes a different
managed thread ID, so isolation headers alone cannot masquerade as threading.

## Shader coverage

Publishing sets `AibouPackagedProject` to the game project name (the SDK does this
when `IsPublishing` is true). This enables `AIBOU_PACKAGED` in that host only. Plain `dotnet run` and `dotnet publish` default
to development compilers, regardless of files in the output directory.

The package contract is **a declared shader set**, not the variants observed on
the smoke device. Every content cook discovers `.aiboumat` materials and emits an
ordinary cooked object at the fixed logical path `Shaders/shaders.bin` in the
shared content package (`shared.pak` on desktop, a hash-named bundle on web; the
hosts resolve it through `manifest.json`). The SDK defaults to D3D12 on Windows,
Vulkan on Linux and WebGPU on web. For a Windows game that can launch with
either desktop backend, set `<AibouGraphicsBackends>D3D12;Vulkan</AibouGraphicsBackends>`
in the game project. A single backend retains its AHS1 archive. A dual-backend
package bundles both archives in AHB1; `UsePackagedShaderArchive()` selects
the one registered by the active RHI. DXIL and SPIR-V compile with DXC from the restored
`Aibou.Sdk` package; if it is missing, cooking fails with the SDK tool path and
restore guidance. WGSL is preprocessed and flattened during cooking; the browser
still validates the generated module and creates actual GPU pipelines.

The jam template's zero-configuration defaults cook its `Aibou/Unlit` material
and renderer-owned built-ins. Add `Content\Shaders.aiboushaders` when the game
uses other renderer options or dynamic shader requests. Its source-generated
JSON schema has an explicit `renderer` DTO (for example
`useDefault3DPasses`, `enableSky`, and `enableSsao`), optional `tiers`,
`sourceOverrides`, `extraPipelineVariants`, `extraShaderVariants`,
`extraGeneratedShaderEntries`, and `extraRequests`. Unknown fields are errors; this schema is deliberately
independent of the runtime `RendererOptions` type. Material names in extras are
content-relative source paths, such as `Player.aiboumat`.

Author shaders as `[AibouShader("Sprout")]`. The generator infers requirements
from the code; use `RequiredFeatures` only for additional constraints. If the
shader has one vertex and one pixel entry, use the generated `Face.Pass` as
the graphics program. The device selects the artifact. You don't specify a
file path, backend language or entry-point string. The original C# methods
remain callable on the CPU.

### S6.1 API migration map

The standard shader API now takes generated references instead of entry names
or source paths:

| Removed API | Use instead |
|---|---|
| `GeneratedShaderModule.CreateShaderCompileRequest(..., "Entry")` and `CompileShader(..., "Entry")` | Pass the generated `ShaderEntryReference`, for example `VfxShaders.ParticleSimEntry`. |
| `ShaderAsset.SetPass(pass, ShaderPassSource)` | Use `SetPass(pass, Face.Module, Face.Programs.Outline)`; for a material override, use `template.WithPass(pass, Face.Module, Face.Programs.Outline)`. |
| `ShaderLibrary.RegisterSurfaceShader` or `new ShaderAsset(..., surfacePath)` | Declare a `[ShaderSurface]` and pass its generated reference and module to `MaterialRegistry.RegisterSurface`. |
| A guessed entry-name pairing | Declare a `[ShaderProgram]` and select `Face.Programs.<Name>`. |

`requestName` remains an optional diagnostic label; it does not select a
shader. Explicit `ShaderCompileRequest`, `IShaderCompiler`, and RHI operations
remain available for engine and advanced backend work. They are low-level
escape hatches, not the standard game-authoring path.

Create the pipeline once, then bind the shader's data by field name after
selecting that pipeline. For example, ClayFace declares a `[ConstantBuffer]`
field `C` of type `Face.Pose`. The same pose drives CPU picking and drawing:

```csharp
var pipeline = ShaderPipelineFactory.CreateGraphics(device, compiler, Face.Module, Face.Pass,
    state => state with { ColorTargetFormats = [device.BackBufferFormat],
                          DepthMode = RhiDepthMode.Disabled, CullMode = RhiCullMode.None });

cmd.SetPipeline(pipeline);
Face.Bindings.SetC(cmd, in Face.C);
cmd.DrawInstanced(3);
```

For compute, use `ShaderPipelineFactory.CreateCompute` and the generated
compute program. Texture and buffer setters take RHI handles. The factory
links only resources used by the selected stages, including fallbacks.
Binding a resource to a pipeline without that declaration is an error.
Don't combine generated setters with manual root slots or bind-group tables.

Use `[ShaderProgram]` when the pairing is ambiguous, not on every shader.
For example, a shader with one shared vertex entry and two pixel entries can
declare these programs on its class:

```csharp
[ShaderProgram("Sky", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(SkyPS))]
[ShaderProgram("Clouds", ShaderProgramKind.Graphics, nameof(FullscreenVS), nameof(CloudPS))]
```

With `Aibou.Shaders` and `Aibou.Shaders.Contracts` imported, callers select
`Lighting.Programs.Sky` or `Lighting.Programs.Clouds`. Each compute entry
already defines a program by itself. A module exposes `.Pass` only when it
has exactly one program. Keep the logical shader name stable when renaming
the C# type. To preserve an ID across a logical rename, pin the existing ID
with `[ShaderAssetId]` or the program's `AssetId` property.

`dotnet publish` cooks every standalone game shader entry, including those in
referenced libraries, even when there is no `Content` folder. The SDK reads
generated metadata before trimming or AOT; it does not execute the game.
Missing or incompatible generator metadata, duplicate shader identities and
unsupported target features fail the cook. Templates and includes have their
own descriptors; they aren't standalone pipeline requests.

### Custom surfaces and graphs

For a material that changes just the outline, declare the standard family
and override that pass. The other passes, including shadows, are inherited.
See the [complete outline example](../tests/Aibou.IntegrationTests/PaintedOutlineShader.cs)
for its vertex input and four render targets.

```csharp
[AibouShader("PaintedOutline")]
[ShaderProgram("Ink", ShaderProgramKind.Graphics, nameof(InkVS), nameof(InkPS))]
[ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
[ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Ink")]
internal static partial class PaintedOutlineShader { /* InkVS and InkPS */ }
```

Register `materials.RegisterSurface(PaintedOutlineShader.Surface, PaintedOutlineShader.Module)`
before resolving the material. In a `.aiboumat`, use `surface` instead of
`template`: its `contractId` and `surfaceId` are the two GUIDs from
`PaintedOutlineShader.Surface.ContractAssetId` and `.SurfaceId`. No pass
file, source override or additional shader request is needed. For 3D content,
set `renderer.useDefault3DPasses` to `true` in `Shaders.aiboushaders`.

For a graph, export the definition from your authoring tool, not from the
game's startup code. For example, using `Aibou.Rhi.Shaders.Graph`:

```csharp
var builder = new ShaderGraphBuilder("Game/Ceramic");
builder.Surface(albedo: builder.Param("Tint", new Vector3(0.1f, 0.4f, 0.7f)));
var asset = ShaderGraphAsset.Create("game:ceramic", builder.Build());
File.WriteAllText(Path.Combine("Content", "Ceramic.aibougraph"), ShaderGraphAssetCodec.Serialize(asset));
```

Use `{"template":"game:ceramic"}` in the material. Read the packaged graph
as UTF-8 and call `materials.RegisterGraph(ShaderGraphRuntime.Load(json))`.
The cooker reads the same bounded definition, including parameters, texture
slots and dependencies, without invoking game code. Direct registration of
an in-memory `ShaderGraph` is for development; packaged builds diagnose it
with `AIBOU099`.

Optional features apply to the entries that reach them. For example, put
`[ShaderEntry(ShaderStageKind.Compute, FallbackEntry = nameof(PortableCS))]`
on a wave-optimized entry to select `PortableCS` on devices without wave
operations. The fallback must use the same stage and interface and must not
require additional features. Without a compatible implementation the request
fails; the renderer never substitutes an unrelated material.

For material quality switches, declare the finite choices in `Shaders.aiboushaders`,
for example `"qualities": [{"name":"base"},{"name":"high","features":["NormalMap"]}]`.
Include a base choice with no extra features for ordinary draws. Omit `qualities`
if there are no switches. `ShaderSet.PlanPipelineVariants()` reports the
normalized stage sets, counts by axis, duplicate count and reasons for exclusions.
This plans what can ship; it doesn't change the game's active quality setting.

For additional variants of game or renderer modules, use
`"extraGeneratedShaderEntries": [{ "module": "AibouUi", "entryPoint": "UiVS" }]`.
`requestName` is a diagnostic label. Additional `defines` must match runtime calls. When invoking
the cooker directly, `--shader-assemblies` takes a file listing the paths of
the untrimmed game and library assemblies, one per line.
For provider-backed standalone sources, `extraRequests` takes `name`,
`entryPoint`, `stage`, and one `logicalPath` such as `Passes/UiOverlay`.
Move old inline or paired source inputs into the source provider or
`sourceOverrides`; the cooker resolves the active target and profile.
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

Windows publish runs exactly one strict `--aibou-run verify --aibou-software`
pass; web publish
runs the existing strict CDP browser smoke. Both load the cooked archive from
the package with no compiler fallback. A missing variant fails immediately
with a `Shader coverage failed` diagnostic listing the requested identity and
the configuration fix. Publish neither captures shaders nor stages DXC into
the payload.

Runtime material profile switching (`MaterialProfileOverrides`, see
[toon-profiles.md](toon-profiles.md)) follows the same declared-set rule:

- The `MToonUnlit`, `MToonLit`, `ToonSubsurface` and `ToonSubsurfaceProfile`
  profiles are draw flags on an already-cooked `Aibou/MToon` permutation. They
  need nothing extra.
- A switch to `Pbr` or a `Custom` template must be declared. One way is a
  companion `.aiboumat` with that template and the same blend mode, alpha
  cutoff, cull mode and features as the source material. Another is an
  `extraPipelineVariants`/`extraShaderVariants` entry naming it. A custom
  template without an `.aiboumat` needs generated entries or logical source requests.

Projects that never switch profiles cook an identical archive.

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
