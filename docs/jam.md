# Make and publish a game

Aibou games are ordinary .NET projects. This guide uses a local NuGet feed built from an Aibou checkout. Once the packages are installed, your game can live anywhere.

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

This writes packages to `artifacts\packages`. From the repository root, install
the newest local template package and register the feed for projects outside
the checkout. The feed registration persists in your user NuGet configuration.
Skip the last command if you already registered it.

```powershell
$feed = (Resolve-Path artifacts\packages).Path
$template = Get-ChildItem $feed -Filter 'Aibou.Templates.*.nupkg' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
dotnet new install $template.FullName
dotnet nuget add source $feed --name AibouWorkspace
```

Create a game anywhere:

```text
dotnet new aibou-jam -n Moonlight -o C:\Games\Moonlight
cd C:\Games\Moonlight
dotnet tool restore
dotnet restore
dotnet test Moonlight.slnx -c Release
dotnet build src\Moonlight.Windows\Moonlight.Windows.csproj -c Debug
dotnet run --project src\Moonlight.Windows\Moonlight.Windows.csproj -c Debug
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

Start in `src\Moonlight.Game\Game.cs`. `LoadContentAsync` loads the player
material once, `Update` advances gameplay at a fixed step, and `Draw` renders
the stage and score. `GameLoop.cs` keeps jump presses across frames without a
simulation step. Windows, Linux and Web hosts are separate projects, with
shared gameplay code in `src\Moonlight.Game/` and content in `Content/`.

Use TDD as gameplay grows: add fast logic coverage under
`test\Moonlight.UnitTests\`, and deterministic Given/When/Then play scenarios
under `test\Moonlight.GameTests\`. Run both with
`dotnet test Moonlight.slnx -c Release`.

Open the generated game folder in VS Code with the C# debugger installed.
F5 builds the Windows project with `dotnet build` and launches it; the task does
not invoke a shell script. For a fixed-frame offscreen run:

```text
dotnet run --project src\Moonlight.Windows\Moonlight.Windows.csproj -c Debug -- --aibou-run verify --aibou-software
```

The engine consumes reserved `--aibou-*` arguments before game code sees them.
`--aibou-run verify` renders three fixed-delta frames and runs registered
`IAibouRunCheck`s. Add `--aibou-frames <1..10000>`,
`--aibou-expect-pixel RRGGBBAA`, or `--aibou-result <path>` as needed;
`--aibou-software` requests a software adapter. These options require verify
mode, except that `--aibou-software` also works in session mode. `--aibou-seed`
works in every mode. Normal runs use the engine-owned real-time loop; no environment-variable
form is supported.

To step a running game, inspect its state and save screenshots from the command
line, see [Drive a running game](live-session.md). `GameInspector.cs` in the
shared project controls what `aibou inspect` shows.

For desktop code Hot Reload and Debug content hot reload:

```text
dotnet tool run aibou -- watch --project src\Moonlight.Windows\Moonlight.Windows.csproj
```

Ctrl+C stops the desktop watched process. For the browser host, use
`aibou watch --project src\Moonlight.Web\Moonlight.Web.csproj --port 8081`. The tool serves on loopback,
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
dotnet tool run aibou -- cook --project src\Moonlight.Windows\Moonlight.Windows.csproj --configuration Debug
dotnet tool run aibou -- cook --project src\Moonlight.Windows\Moonlight.Windows.csproj --rid win-x64 --force
```

`aibou cook` invokes the SDK's `AibouCookContent` target and prints its package
directory. `--force` removes that target's `.cook.stamp` before invoking MSBuild.

Cooking uses every CPU core. To leave some free, pass `--jobs` (or `-j`), like
make: `aibou cook -j 4`. For ordinary builds and publishes, set the
`AibouCookJobs` property instead, in the project file, on the command line
(`dotnet publish -p:AibouCookJobs=4`) or as an environment variable. The number
only changes how long a cook takes, never its output.

The MSBuild integration calls this cooker contract:

```text
Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>] [--dxc <path>] [--jobs <count>]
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
dotnet tool run aibou -- publish --project src\Moonlight.Windows\Moonlight.Windows.csproj --rid win-x64
dotnet tool run aibou -- publish --project src\Moonlight.Windows\Moonlight.Windows.csproj --rid win-arm64
dotnet tool run aibou -- publish --project src\Moonlight.Linux\Moonlight.Linux.csproj --rid linux-x64
dotnet tool run aibou -- publish --project src\Moonlight.Linux\Moonlight.Linux.csproj --rid linux-arm64
dotnet tool run aibou -- publish --project src\Moonlight.Web\Moonlight.Web.csproj --rid browser-wasm
```

Native Windows and Linux publishes are self-contained. The tool builds to a
fresh staging folder, then runs the packaged host when the current OS and
architecture match the target with
`--aibou-run verify --aibou-software` for three frames before writing a ZIP.
Cross-published native targets are packaged without trying to execute an
incompatible host binary.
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
dotnet publish src\Moonlight.Web\Moonlight.Web.csproj -c Release -p:WasmEnableThreads=true -p:AibouThreadSmoke=true -p:AibouPackagedProject=Moonlight.Web -o artifacts\jam-threaded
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

Publishing sets `AibouPackagedProject` to the name of the executable project being
published, including in the nested build that a WebAssembly publish runs. This
enables `AIBOU_PACKAGED` in that host only: the libraries it references neither
cook content nor compile differently. Plain `dotnet run` defaults to development
compilers, regardless of files in the output directory.

Content cooks again only when a content file, a shader assembly or the cooker
changes, and a web bundle is compressed again only when its contents change.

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
| `GeneratedShaderModule.CreateShaderCompileRequest(..., "Entry")` and `CompileShader(..., "Entry")` | Pass the generated `ShaderEntryReference`, for example `VFXShaders.ParticleSimEntry`. |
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
                          DepthMode = RHIDepthMode.Disabled, CullMode = RHICullMode.None });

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

### Standard surface evaluator

For a material that changes standard shading values without replacing shader
stages or render passes, add `[SurfaceEvaluator]` to a standard surface:

```csharp
[AibouShader("Game/Weathered")]
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard)]
internal static partial class WeatheredSurface
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = input.BaseColor * 0.8f;
        output.Roughness = 0.75f;
        return output;
    }
}
```

The signature must be `static SurfaceValues Evaluate(SurfaceValues input)`.
Copy the input to retain fields you do not change. Its fields have these
coordinate spaces and units:

- `TexCoord` and `TexCoord1` are primary and secondary mesh UVs. `VertexColor`
  is interpolated RGBA. `WorldPosition` is the deformed world-space point.
- `RestPosition` is the original mesh position in object space, before morphing
  or vertex modification. `ObjectPosition` is the morphed and modified position
  in object space, before skinning. Both use the mesh's object-space units.
- `RestNormal` is the original object-space mesh normal before morphing and
  skinning; normalize it before using it as a direction if needed.
- `Normal` is the unit world-space shading normal. `BaseColor` is linear RGB.
  `Roughness` is perceptual, clamped to `[0.04, 1]`.
- `Custom0` through `Custom3` are the four per-object `Float4` material rows,
  with no built-in units. They contain the resolved material values, including
  any active per-instance override.

The evaluator runs after standard texture sampling and before lighting; it
does not replace geometry, coverage, lighting, or any render pass. The
renderer preserves the original vertex stream for surface evaluators so the
rest and object-space inputs are not taken from a pre-skinned cache.
`SurfaceResources.SampleCustom0(uv)` samples the separate `custom0` texture
slot with linear filtering and wrap addressing; it returns white when that
slot is unbound. It is available only inside `[SurfaceEvaluator] Evaluate`
and its reachable helpers, and emits for HLSL and WGSL. The `Custom0` vector
row and `SampleCustom0` texture are independent even though both use the
`custom0` parameter name.

Material content can initialize the rows through `AibouMaterial.SetScalar`,
`SetVector`, and `SetTexture` using `MaterialParameterNames.Custom0` through
`Custom3`. Scalar values occupy each row's X component; vector values set its
full `Float4`. The render scene can override a row per instance:

```csharp
using System.Numerics;
using Aibou.Content.Assets;

// material, pigmentTexture, scene, mesh, materialHandle, and world are already resolved.
material.SetVector(MaterialParameterNames.Custom0, new Vector4(0.8f, 0.5f, 0.2f, 1f));
material.SetScalar(MaterialParameterNames.Custom1, 0.45f);
material.SetTexture(MaterialParameterNames.Custom0, pigmentTexture);

uint instance = scene.AddInstance(mesh, materialHandle, world);
scene.SetMaterialCustomVector(instance, MaterialParameterNames.Custom0, new Vector4(1f, 0.7f, 0.3f, 1f));
scene.SetMaterialCustomScalar(instance, MaterialParameterNames.Custom1, 0.3f);
scene.ClearMaterialCustomOverride(instance, MaterialParameterNames.Custom1);
```

`SetMaterialCustomVector` replaces the whole `Float4` row. The scalar form
changes X and preserves YZW. Clearing an override restores the value resolved
from the material asset. Names are `custom0` through `custom3` and are matched
case-insensitively. `SetTexture(custom0, ...)` addresses a texture slot, not
the custom vector row.

The generator translates this C# method and its reachable supported shader
helpers to HLSL and WGSL; do not add raw shader source. Helpers may be static
methods on the shader class or in a `[ShaderModule]`, and must stay within the
shader translator's supported subset. This is a surface-only contract: declare
exactly one Standard surface, with no shader entries, programs, templates,
pass overrides, resource bindings, or advanced feature requirements. The
evaluator cannot use stage-only inputs such as vertex or pixel built-ins. It may
be combined with the vertex and coverage hooks below.

Register it before resolving materials with
`materials.RegisterSurface(WeatheredSurface.Surface, WeatheredSurface.Module)`.
For a `.aiboumat`, use `surface` rather than `template`; take `contractId` and
`surfaceId` from `WeatheredSurface.Surface.ContractAssetId` and `.SurfaceId`.
These generated IDs are based on the declared shader and surface identities,
not guessed from the C# type name. Keep those declared identities stable when
renaming the type. The generated surface contract records `HasEvaluator`;
there is no GPU entry or program to register separately.

### Standard vertex and coverage hooks

A standard surface can combine any subset of `[SurfaceEvaluator]`,
`[VertexModifier]`, and `[CoverageEvaluator]`. The generator flattens the
reachable supported C# methods into the surface module artifact; these hooks
do not add GPU entries or programs. The following example uses all three:

```csharp
using Aibou.Shaders;

[AibouShader("Game/WaveCutout")]
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard)]
internal static partial class WaveCutout
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.Roughness = 0.6f;
        return output;
    }

    [VertexModifier(0.35f)]
    internal static Float3 Displace(
        Float3 restPosition, Float3 position, Float3 normal, Float2 texCoord, float time)
    {
        float wave = 0.12f * ShaderMath.Sin(restPosition.y * 2.0f + texCoord.x + time);
        return new Float3(wave, 0.0f, 0.0f);
    }

    [CoverageEvaluator]
    internal static float Coverage(Float2 texCoord, float alpha) =>
        texCoord.x < 0.5f ? 0.0f : alpha;
}
```

`[VertexModifier(maxDisplacement)]` requires a finite, positive conservative
bound in object-space units. The basic provider is static
`Float3 Displace(Float3 restPosition, Float3 position, Float3 normal,
Float2 texCoord, float time)`. `restPosition` is the mesh's original
object-space vertex; `position` is the current object-space position after
morphs; `normal` is the normalized object-space normal after morphs; and
`texCoord` is the primary UV. `time` is total elapsed time in seconds, not a
frame delta. The returned `Float3` is an object-space **offset** added to
`position`—it is not a replacement position. The modifier runs after morphing
and before skinning and world transformation. When motion history is available,
the renderer evaluates it for the previous morphed position and previous
rendered time as well; without history, it reuses the current modified position
for the previous vertex. Keep the declared maximum at least as large as every
returned offset magnitude; the renderer uses it to conservatively expand
culling bounds.

For material-controlled deformation, append `Float4 custom0, Float4 custom1,
Float4 custom2, Float4 custom3` after `time`. These are the same four rows
that `SurfaceValues` exposes, including instance overrides. For example,
HeadLab uses the part's finish and enabled clay layers to displace the mesh
and its shadow together. Bound the offset across **all** supported settings.

`[CoverageEvaluator]` requires static
`float Coverage(Float2 texCoord, float alpha)`. Return the updated alpha;
the renderer then applies the material's alpha cutoff to that result in the
supported color, depth, shadow, reflective-shadow-map, and applicable outline
passes. For an alpha-cutout material, set a positive cutoff on the material.
The example's zero alpha discards the left half at that cutoff. Coverage is
evaluated independently of the full lighting evaluator.

Each hook has one exact provider name and signature. Keep the declaration on
one Standard surface and do not add shader entries, programs, templates, pass
overrides, bindings, advanced feature requirements, or stage-only inputs.
Supported helpers must remain in the C# shader translator's subset; raw HLSL
and WGSL are not accepted. The generated contract keeps `HasEvaluator` for the
M1 evaluator, records `MaxDisplacement` (zero when no modifier is present),
and sets `HasCoverage` when coverage is present.

Displacement and coverage are not supported by the `MeshletForward` path;
requests using either hook with meshlets are rejected rather than silently
falling back. Other unsupported pass combinations are rejected during shader
planning/cooking.

### Standard PBR light evaluator

To replace only the direct-light response of a standard PBR surface, add one
`[LightEvaluator]` method. It may be combined with `[SurfaceEvaluator]`,
`[VertexModifier]`, and `[CoverageEvaluator]` on the same entry-free Standard
surface:

```csharp
using Aibou.Shaders;

[AibouShader("Game/Glazed")]
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard)]
internal static partial class GlazedSurface
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        Float4 pigment = SurfaceResources.SampleCustom0(input.TexCoord);
        output.BaseColor = input.BaseColor * pigment.xyz * input.Custom0.xyz;
        output.Roughness = input.Custom1.x;
        return output;
    }

    [LightEvaluator]
    internal static Float3 EvaluateLight(
        Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness)
    {
        float nDotL = ShaderMath.Max(ShaderMath.Dot(normal, lightDir), 0.0f);
        float viewTerm = 0.8f + 0.2f * ShaderMath.Max(ShaderMath.Dot(normal, viewDir), 0.0f);
        return baseColor * (nDotL * viewTerm * (1.0f - 0.25f * roughness));
    }
}
```

The exact signature is `static Float3 EvaluateLight(Float3 baseColor,
Float3 normal, Float3 viewDir, Float3 lightDir, float roughness)`. Colors
are linear RGB; normal, viewer direction, and light direction are normalized
world-space vectors; roughness is perceptual `[0.04, 1]`. Return a
unit-radiance direct response **including the light-facing cosine**. Do not
include light color/intensity, distance or spot attenuation, or shadowing:
the renderer applies those once outside the evaluator.

The hook is for standard PBR direct lighting in `ForwardMain` and
`Transparent`, for both HLSL and WGSL artifacts. It affects directional and
point/spot local lights, including clustered local-light selection. It does
not affect indirect/IBL/probe lighting, emissive, fog, custom graph lighting,
MToon, or Unlit shading. It is not a shadow, depth, or outline hook.
`MeshletForward` is unsupported: leave that pass out of the surface and an
explicit request is rejected rather than silently ignored.

Keep exactly one static provider on a single Standard surface, with no shader
entries, programs, templates, pass overrides, bindings, advanced feature
requirements, or stage-only inputs. The generated contract records
`HasLightEvaluator`; generated HLSL/WGSL artifacts supply the `EvaluateLight`
function. No separate entry or program is registered. The generator reports
an invalid signature/composition with `AIBOU092` and duplicate providers with
`AIBOU093`.

### Combine light and shadow on a Standard surface

Use this instead of `[LightEvaluator]` when the material needs to choose
its own shade colour and threshold. Add both functions to one Standard surface:

```csharp
[SurfaceEvaluator]
public static SurfaceValues Evaluate(SurfaceValues input)
{
    SurfaceValues result = input;
    result.BaseColor = input.VertexColor.xyz;
    return result;
}

[SurfaceLighting]
public static Float3 Light(SurfaceValues s, LightValues lights)
{
    float key = ShaderMath.Dot(s.Normal, lights.LightDirection) * lights.Shadow;
    return s.BaseColor * (key > s.TexCoord1.y ? lights.LightColor : s.Custom0.xyz)
        + lights.LocalLights;
}
```

`Light` receives the evaluated material plus original geometry and custom
rows. `ViewDirection` and `LightDirection` are unit world directions toward
the camera and sun. `LightColor` includes intensity, not `Shadow` (visibility
0–1). `AmbientIrradiance` is diffuse receiver irradiance; `LocalLights` is
already shaded local radiance. Return final linear RGB including any emission;
the renderer still applies coverage, fog and post effects. Only ForwardMain
and Transparent call `Light`; these materials bypass deferred shading.

### Discover, edit, and migrate a material library

Use `Aibou.Sdk` for the material library, reference `Aibou.Rendering` for
the typed instance setters, and add a project or package reference to the
library from the game. Make the shader class public so the game can reach
its generated members. The SDK reads the generated surface descriptors
from referenced libraries during cook; it does not execute game startup code
to discover surfaces. No extra shader manifest entry or runtime compiler is
needed. Register the generated surface with the renderer's material registry
at startup, before loading or resolving materials:

```csharp
using Aibou.Shaders;

[AibouShader("Game/Weathered")]
[ShaderAssetId("fb640b0f-abbf-4ba4-b16e-a38f30547129")]
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard, AssetId = "51322bea-e1d4-459d-8d18-1abf7a62d265")]
[SurfaceParameter("Tint", 0, 1f, 1f, 1f, 1f)]
[SurfaceParameter("FinishRoughness", 1, 0.45f)]
public static partial class WeatheredSurface
{
    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        SurfaceValues output = input;
        output.BaseColor = input.BaseColor * input.Custom0.xyz;
        output.Roughness = input.Custom1.x;
        return output;
    }
}
```

At runtime, register the generated module before resolving materials. The
shader's generated parameter accessors set material defaults and per-instance
overrides without stringly typed row names:

```csharp
using System.Numerics;
using Aibou.Content.Assets;

var surfaceTemplate = renderer.Materials!.RegisterSurface(
    WeatheredSurface.Surface,
    WeatheredSurface.Module);

var material = new AibouMaterial
{
    Name = "Weathered",
    ShaderSurfaceContractId = WeatheredSurface.Surface.ContractAssetId,
    ShaderSurfaceId = WeatheredSurface.Surface.SurfaceId,
    ShaderSurfaceLayoutVersion = surfaceTemplate.SurfaceLayoutVersion
};
WeatheredSurface.Parameters.SetTint(material, new Vector4(0.8f, 0.5f, 0.2f, 1f));
WeatheredSurface.Parameters.SetFinishRoughness(material, 0.45f);

// content is the game's ContentManager; mesh and world are already resolved.
var materialHandle = content.RegisterMaterial(material);
var scene = renderer.Scene;
uint instance = scene.AddInstance(mesh, materialHandle, world);
WeatheredSurface.Parameters.SetTint(scene, instance, new Vector4(1f, 0.7f, 0.3f, 1f));
WeatheredSurface.Parameters.SetFinishRoughness(scene, instance, 0.3f);
WeatheredSurface.Parameters.ClearTint(scene, instance);
WeatheredSurface.Parameters.ClearFinishRoughness(scene, instance);
```

`[SurfaceParameter]` is repeatable on the shader class. Its name becomes a
typed accessor under `<ShaderClass>.Parameters`; the integer selects one of
the four per-object `Float4` rows. Four default components declare a vector
parameter, while one default declares a scalar parameter. The generator emits
material setters such as `SetTint(AibouMaterial, Vector4)` and instance
setters/clearers such as `SetTint(RenderScene, uint, Vector4)` and
`ClearTint(RenderScene, uint)`; scalar parameters similarly produce
`SetFinishRoughness` overloads taking `float`. The instance setter changes only that
instance's row; clearing restores the material's value. The evaluator reads
the same rows through `SurfaceValues.Custom0`–`Custom3` (scalar values use X).
The generated methods keep call sites typed while the shader contract and
material asset retain stable parameter names and defaults. Avoid reserved
built-in parameter names: `Roughness` is reserved for the built-in PBR material
field and cannot also name a typed custom row. Use a distinct name such as
`FinishRoughness` for a custom value in a `CustomN` row.

After the renderer has requested pipelines for the surface, developer tooling
can inspect those cached variants without compiling anything:

```csharp
var cachedVariants =
    renderer.ShaderLibrary!.Pipelines.GetCachedSurfaceVariants(surfaceTemplate.Shader);
```

This reports only variants already in the cache; see
[surface diagnostics](diagnostics.md#material-surface-diagnostics) for the
variant key and selection-reason fields.

`SurfaceResources.SampleCustom0` is part of the standard surface interface; it
uses the renderer-managed `custom0` texture slot and sampler rather than an
authored physical binding. Renderer-owned frame/object/material and lighting
resources likewise come from the selected pass family. The surface diagnostic
snapshot's `Bindings` list is for resources declared by the surface contract;
`RendererBindings` separately reports renderer-managed helper resources such
as the `custom0` texture and sampler. Neither list enumerates every inherited
pass resource. Evaluator-only Standard surfaces cannot declare their own
resource bindings.

Store a material in `Content`, using the generated stable identities rather
than a C# type name:

```json
{
  "surface": {
    "contractId": "fb640b0f-abbf-4ba4-b16e-a38f30547129",
    "surfaceId": "51322bea-e1d4-459d-8d18-1abf7a62d265",
    "layoutVersion": 1
  },
  "params": {
    "baseColor": [0.8, 0.5, 0.2, 1.0],
    "roughness": 0.45
  },
  "vectors": {
    "custom0": [1.0, 1.0, 1.0, 1.0]
  },
  "custom": {
    "custom1": 0.45
  }
}
```

Save this as `Content/Weathered.aiboumat`. To use the asset instead of the
in-memory example, replace `content.RegisterMaterial(material)` with
`await content.LoadMaterialAsync("pak://Weathered.aiboumat")` after mounting
the published package. The GUIDs match `WeatheredSurface.Surface.ContractAssetId`
and `.SurfaceId`; keep both stable when editing the shader. Changing the
material values does not require a layout-version bump; the cooker tracks
`.aiboumat` edits independently from the surface parameter schema. Set
`surface.layoutVersion` to the surface descriptor's `LayoutVersion`; the
example uses the default version 1. When constructing an `AibouMaterial` in
code, set `ShaderSurfaceLayoutVersion` from the registered
`MaterialTemplate.SurfaceLayoutVersion` as shown above. A legacy material's
default of 1 is only correct when the registered surface also uses version 1.
In this asset, `params.roughness` is the reserved built-in material property;
the separate `custom.custom1` value supplies the scalar row exposed as
`FinishRoughness`.

The cooker finds the material and referenced library surface, then includes
the required generated shader variants in the packaged archive. Library source,
reachable `[ShaderModule]` helpers, and `.aiboumat` files are build/cook inputs:
edit them normally and rebuild or cook. The SDK's dependency tracking
invalidates the affected generated output when one changes; unrelated content
remains incremental. Runtime playback uses the packaged archive and needs
neither library source nor a compiler. The
[packaged SDK consumer](../tests/_packaged-sdk/README.md) and its
[M3 surface library](../tests/_packaged-sdk/Fixtures/M3ShaderLibrary/SurfaceReplayM3Shader.cs)
are reference examples for the external-library and typed-parameter APIs.

For code hot reload, construct a fresh generated module and ask the registry
to replace the already-registered stable surface:

```csharp
if (!renderer.Materials!.TryReloadSurface(
        WeatheredSurface.Surface,
        WeatheredSurface.CreateModule(),
        out IReadOnlyList<string> errors))
{
    foreach (string error in errors)
        logger.LogWarning("{SurfaceReloadError}", error);
}
```

For a code hot-reload pump, use the opt-in change sink so module creation and
replacement happen at the pump's frame-boundary dispatch:

```csharp
var surfaceReloadSink = renderer.Materials!.CreateSurfaceReloadSink(
    WeatheredSurface.Surface,
    () => WeatheredSurface.CreateModule(),
    errors => logger.LogWarning("{SurfaceReloadErrors}", string.Join("; ", errors)));
// Include surfaceReloadSink in the host's IChangeSink registrations.
```

`TryReloadSurface` accepts only a surface already registered under that
stable reference. A successful reload replaces its composition and retires
the old pipelines. Updated defaults apply to cached instances while active
per-instance overrides remain in effect. A rejected reload returns diagnostics
and leaves the last-good composition, sources, and pipelines in place.
Preserve the contract and surface IDs, family, pass paths, provider set,
resource bindings, and parameter layout for a compatible edit. Parameter
names, scalar/vector types, and row assignments must remain the same. A
default-value change does not change the layout: after successful reload it
updates instances without an override, while active per-instance overrides
remain in effect. Changes to the serialized parameter layout, such as adding,
removing, or retyping a parameter or assigning it to a different row, require
an intentional migration: bump the source declaration's
`LayoutVersion`, update affected material assets and their values, and recook.
The live reload API rejects a layout-version or schema mismatch; activate the
migrated surface layout through the normal registration/startup path instead.
For example, change its declaration after a layout migration:

```csharp
[ShaderSurface("Standard", ShaderSurfaceFamily.Standard,
    AssetId = "51322bea-e1d4-459d-8d18-1abf7a62d265", LayoutVersion = 2)]
```

`.aiboumat` stores
`surface.layoutVersion` beside its contract and surface IDs; a missing value
is treated as version 1. If an asset's authored version does not match the
registered surface descriptor, loading fails with an `InvalidDataException`
that directs you to migrate the material or recook it. Do not silently reinterpret
old serialized values using a new layout.

To migrate a custom pass that only changes standard surface values, move its
material math into `[SurfaceEvaluator]` on a `ShaderSurfaceFamily.Standard`
surface, declare its tunable inputs with `[SurfaceParameter]`, and remove the
custom pass/program override. The standard renderer then owns forward,
depth, shadow, and other supported passes; authored evaluator code only
changes the surface values. Keep an explicit pass override only when the pass
itself is the feature (for example, a custom outline); use a different
renderer extension for non-standard geometry or render work. See
[Custom surfaces and graphs](#custom-surfaces-and-graphs) for pass override
boundaries.

For a graph, export the definition from your authoring tool, not from the
game's startup code. For example, using `Aibou.RHI.Shaders.Graph`:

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
dotnet tool run aibou -- deploy itch --project src\Moonlight.Web\Moonlight.Web.csproj --rid browser-wasm --itch studio/moonlight
dotnet tool run aibou -- deploy itch --project src\Moonlight.Windows\Moonlight.Windows.csproj --rid win-x64 --itch studio/moonlight
dotnet tool run aibou -- deploy itch --project src\Moonlight.Linux\Moonlight.Linux.csproj --rid linux-x64 --itch studio/moonlight
dotnet tool run aibou -- deploy steam --project src\Moonlight.Windows\Moonlight.Windows.csproj --rid win-x64 --app-id 123456 --depot-id 123457 --steam-user studio_build
dotnet tool run aibou -- deploy steam --project src\Moonlight.Linux\Moonlight.Linux.csproj --rid linux-x64 --app-id 123456 --depot-id 123458 --steam-user studio_build
```

Install and authenticate butler or SteamCMD separately. itch channels are
`html5`, `windows-x64`, `windows-arm64`, `linux-x64` and `linux-arm64`. Steam
deploy supports Windows and Linux native RIDs; browser-WASM is rejected. It
generates a SteamPipe VDF and stages a build only; it does not set a live branch.
For CI, set `STEAM_USERNAME` and provide a password-free cached Steam
`config.vdf` as base64 in `STEAM_CONFIG_VDF_B64`. Complete Steam Guard
authentication once outside CI, then protect that cached config as a GitHub
Actions secret. Steam deployment never accepts or saves a password; do not put
one in the cached config. The jam starter's release workflow also supports
optional itch.io and Steam uploads when the matching Actions secrets and
repository variables are configured.
