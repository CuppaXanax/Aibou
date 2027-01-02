# Aibou ShaderToy

## Adding a showcase (document format v1)

Place a UTF-8 `*.aiboushader` JSON file anywhere under `tools\Aibou.ShaderToy\Showcase\`,
including nested folders. No registration or project edit is needed. Rebuild the head to refresh
its embedded gallery. The file stem is its command-line name; use a unique stem or qualify it by
folder, e.g. `--showcase=Surprises\Prism --time=3.5 --capture=prism.png` (seconds).

```json
{
  "Title": "Prism",
  "Description": "UV coordinates with a blue channel control.",
  "Tags": ["colour", "study"],
  "Source": "[Slider(0f, 1f, 0.25f)] public float Blue;\nstatic Float4 Image(Float2 uv) { return new Float4(uv.x, uv.y, U.Blue, 1f); }",
  "Values": { "Blue": [0.65] }
}
```

For multiline shaders, replace `"Source": "..."` with `"SourceFile": "Prism.cs"` and put
`Prism.cs` beside the JSON. Use a sibling filename, not a path. The file contains the shader
members described below. Save in the IDE always writes self-contained JSON with inline `Source`.
`Title` defaults to the file stem. `Description`, `Tags` and `Values` are optional. Values are
arrays of numbers keyed by field name: `[value]`, `[0]` or `[1]` for toggles, `[x,y]` for points,
and `[r,g,b,a]` for colours. Omitted values use the attribute defaults. An optional same-stem
PNG (`Prism.png`) supplies the gallery thumbnail. Existing `Source` + `Values` documents still work.

`Shared\Aurora.cs` is an embedded **editable document**, not a prebuilt GPU pipeline. After 180 ms
without an edit (90 ms in the browser) the compiler translates the latest text with the same Roslyn-based translator used
by Aibou's generator. User C# is never emitted or executed. Desktop translation and native shader
compilation run in the background. Browser translation runs locally in a dedicated module worker
with a second .NET runtime. WebGPU asynchronously validates the candidate pipelines before swap.
An unsuccessful edit leaves the last good shader running; the status line shows the first problem.

The built-in studies are `StarTide`, `CloudPuzzle`, `Windwood`, `DistanceLab`, `RubyCuts`,
`WitchEye`, `HitParade`, `PrismBox`, `LilyRain`, `PhaseBraid`, `MelonGlass`, `EmberRoll`
and `Oracle`. Try dragging both endpoints of Phase Braid, or slow down Oracle to inspect the
refracted markings. The gallery also includes Aurora, templates and nested documents. Use a
forward slash inside WSL: `--showcase=Surprises/GlassHeart --frames=110`.

## Author a shader

Write C# **members** (no class or namespace). Place slider, colour, toggle and point constants
before methods. Every image or buffer entry is a `static Float4` function taking `Float2 uv`.
`Float2/3/4`, `ShaderMath` functions and the `U` uniform block are in scope. For example:

```csharp
[Slider(0f, 8f, 3f)] public float Pulse;
[Colour(0.1f, 0.75f, 1f)] public Float4 Tint;
[Toggle(true)] public float Animate;
[Point(0.5f, 0.5f)] public Float2 Center;

static Float4 Image(Float2 uv)
{
    float x = (uv.x - U.Center.x) * U.Aspect;
    float y = uv.y - U.Center.y;
    float phase = 24f * Sqrt(x * x + y * y) - U.Time * U.Pulse * U.Animate;
    float k = 0.5f + 0.5f * Cos(phase);
    return new Float4(k * U.Tint.x, k * U.Tint.y, k * U.Tint.z, U.Tint.w);
}
```

* `uv` runs from top left `(0,0)` to bottom right `(1,1)`. `U.Resolution` and
  `U.InverseResolution` are `Float2`; `U.Aspect` is width/height. `U.Time`, `U.Delta` are seconds;
  `U.Speed` is a multiplier; `U.Frame` is `uint`. `U.Date` is local year, month, day, seconds since midnight.
* `U.Mouse`, `U.Press`, `U.Drag` are pixel positions and held displacement; `U.Buttons` is a `uint`
  bit mask (left 1, right 2, middle 4). Drag a point handle to edit normalised coordinates.
* Up to eleven public fields fit the portable 256-byte constants budget. The built-ins occupy
  80 bytes; each parameter occupies a 16-byte row. Slider arguments are min, max, initial.
  Colour components are RGBA in `[0,1]`, with alpha defaulting to one. Toggle values are floats
  (`0`/`1`). Controls update constants without recompilation. **Save** and **Open** round-trip
  the source and changed parameter values as `.aiboushader` JSON. The browser also keeps the
  workspace in tab session storage. External picture data is not embedded.
* Optional `BufferA`, `BufferB`, `BufferC`, `BufferD` run in that order before mandatory `Image`.
  Read `A.SampleLevel(Linear, uv, 0f)` and similarly `B`, `C`, `D`. Earlier passes supply this
  frame; a pass reads its own and later buffers from the previous frame. Unwritten inputs are
  transparent black. Feedback is ping-ponged in RGBA16F and cleared on shader replacement, seek,
  reset and resize. While paused, parameter and pointer changes re-run only `Image` against the
  frozen history. `Noise` is a deterministic 256² texture; **Image** selects `Picture`.
* Use `const` and initialized `static readonly` fields for non-parameter constants. `Float2x2`
  takes row-major arguments; use `Mul(matrix, vector)` for matrix products. `Refract` takes
  two vectors and a scalar index ratio. `Mod` uses floor division even for negative values.
  Intrinsics are case sensitive: `Frac`, `Lerp`, `Smoothstep`, `Ddx`, `Ddy`, `Fwidth`.
  Fixed-size local arrays like `float[] a = new float[4];` and
  `Span<float> w = stackalloc float[] { 1f, 2f };` lower to shader-local storage.
  Managed arrays require a single constant dimension of 1–4096; dynamic allocation is unsupported.
* Pause/play, advance one 1/60-second step, reset, change speed or internal resolution, scrub
  0–120 seconds, toggle fullscreen and save the viewport as PNG from the toolbar. **Stats** toggles
  a frame-time plot; an unavailable GPU clock is not reported as zero. Keep Stats hidden when
  measuring the isolated retained-composition path.

## Workspace

- Ctrl+N creates a gradient document. Ctrl+O opens a document in a tab; Ctrl+S saves and
  Ctrl+Shift+S chooses a new location. Ctrl+Tab switches tabs and Ctrl+W closes the active tab.
  A dot marks unsaved edits. Ctrl+G searches the gallery. Ctrl+Shift+P searches commands and
  recent desktop files. Escape dismisses an overlay. Launch with `--gallery` or `?gallery` to
  open the gallery immediately.
- On narrow windows the editor wraps long lines, parameter groups wrap as units and less-used
  toolbar actions move to **Commands**. The active tab and selected source language use the
  accent colour. The clock beside the scrubber displays elapsed simulation minutes and seconds.
- Ctrl+Space or `.` requests completion. Desktop uses Roslyn Features 4.14; the browser uses
  semantic lookup. Hover identifiers for signatures, click problems to select their source,
  use the gutter to fold, and Ctrl+F / Ctrl+H to find / replace. HLSL and WGSL show the last
  successful translation read-only. Return to **C#** to edit.
- Drag the dividers to resize panes. Ctrl+Shift+T switches theme. The Windows backend button
  restarts with the other backend. Changes to tabs, values and layout are autosaved after 450 ms
  to `Aibou\ShaderToy\session.json` under the user's local application data directory, or to
  `sessionStorage` in the browser. Capture, verification and explicit showcase runs are isolated
  from the normal workspace.
- After a device loss, recovery displays a safe colour and leaves the editor intact. Edit the
  quarantined source to run a new revision. On WSL, after the dispatcher returns and the GPU
  and X11 owners shut down, the host uses libc `_Exit` to avoid hanging in process-exit handlers.

## Build and run

Run from the checkout root in PowerShell with SDK 11.0.101, using the configured NuGet feeds. Expect
AVA3001 only in the [private adapter](../../docs/adr/ADR-0040-avalonia-rhi-backend.md). Commands
below target ARM64; choose a matching RID on other machines. The desktop examples use an installed
.NET 11 runtime. DXC must be on PATH or in `VULKAN_SDK\Bin`.

### Windows

```powershell
dotnet publish tools\Aibou.ShaderToy\Windows -r win-arm64 --self-contained false -c Release -o artifacts\ShaderToy\Windows
.\artifacts\ShaderToy\Windows\Aibou.ShaderToy.Windows.exe --d3d12 --verify-editor
.\artifacts\ShaderToy\Windows\Aibou.ShaderToy.Windows.exe --vulkan --verify-editor
```

### Linux / WSLg

Use an X11 display, Vulkan 1.3 loader/driver and .NET 11. The WSL shim translates only the input and
output file paths for the Windows `dxc.exe` available on WSL's PATH. Keep the output on the mounted
Windows volume. On native Linux use `dotnet` with the same DLL, omitting the shim and using Linux DXC.

```powershell
dotnet publish tools\Aibou.ShaderToy\Linux -r linux-arm64 --self-contained false -c Release -o artifacts\ShaderToy\Linux
wsl -d FedoraLinux-45 -- bash -lc 'export AIBOU_DXC_PATH=$PWD/tools/Aibou.ShaderToy/Linux/dxc-wsl; dotnet artifacts/ShaderToy/Linux/Aibou.ShaderToy.Linux.dll --verify-editor'
```

### Browser

Requires `wasm-tools`. Serve the published `wwwroot` as static files on localhost or HTTPS, with
`.wasm` served as `application/wasm`. For example:

```powershell
dotnet publish tools\Aibou.ShaderToy\Web -c Release -o artifacts\ShaderToy\Web
python -m http.server 8080 --bind 127.0.0.1 --directory artifacts\ShaderToy\Web\wwwroot
```

Open `http://127.0.0.1:8080` in a WebGPU-enabled browser. Click the editor, type, undo and resize.
During a normal cold start, the WebGPU canvas runs Aurora directly from generated WGSL while
the IDE loads. This is a live rendering, not a screenshot. `Bake` translates embedded documents
at build time; an exact source match can skip Roslyn, including on undo. Changed text goes to the
local worker. `First Aurora GPU frame` measures the startup rendering, **not** IDE readiness;
`Edit to present` is logged separately by the managed viewport.
Use `http://127.0.0.1:8080/?verify-live` for the edit and feedback check. This skips session autosave.
The browser console lists the WASM resources and loaded managed assemblies. The native libraries
are statically linked: inspect `emcc-link.rsp` and `pinvoke-table.h` under
`tools\Aibou.ShaderToy\Web\obj\Release\net11.0-browser\wasm\for-publish`. Browser engine internals
are not part of the app's WASM module inventory.

### Diagnostics and tests

Desktop `--verify-editor` checks routed text, undo, redo and Roslyn completion. `--verify-live`
performs a failing edit, runs four feedback passes and checks HDR and frozen history on the GPU before
restoring Aurora. `--verify-recovery` explicitly idles a healthy native device and injects a loss
notification; it does not remove the physical adapter. Add `--capture=path.png` to replay the
entire window to an offscreen texture and exit. Add `--showcase=Orbit` to capture only that shader's
viewport. Use `--time=3.5` to start paused at that time (not a replay of prior simulation frames),
`--frames=600` to let a simulation run that many frames before capture,
and `--theme=light` or `--theme=dark` for the shell. Desktop `--small` requests 750 × 480 DIPs.
In the browser use `?showcase=Orbit&time=3.5&theme=light` and **PNG**, or append `&capture`
to download automatically. Use `?showcase=Surprises/InkWeather&frames=110&capture` for feedback;
do not combine a paused `time` with a request to develop history. A pixel readback only occurs
on capture or verification.

`Edit to present` ends at submission/presentation. `Edit to GPU readback` includes the debounce,
compilation, pipeline creation and an explicit pixel check (full texture transfer on desktop,
one pixel on WebGPU). It is not physical display scanout latency. The 120-frame allocation sample
reports both the full UI thread and the `Animate` call, including managed RHI work and interop.
Browser values exclude JavaScript allocations.

Desktop stdout lists adapter, scale, managed assemblies and native modules after presentation. Check
the logs **and** published files for Skia. Use fresh output folders to avoid leftovers.

```powershell
Get-ChildItem artifacts\ShaderToy -Recurse -Filter '*Skia*'
dotnet test tests\Aibou.ShaderToy.Tests
dotnet test tests\Aibou.ShaderToy.Tests --filter 'FullyQualifiedName~ShowcaseTests'
dotnet test tests\Aibou.UnitTests --filter 'FullyQualifiedName~DrawingGeometryTests'
dotnet test tests\Aibou.IntegrationTests --filter 'FullyQualifiedName~DrawingGpuE2ETests'
dotnet test tests\Aibou.UnitTests --filter 'FullyQualifiedName~AssemblyLayeringGuardrailTests'
```

`ShowcaseTests` discovers every embedded document, requires translation and renders a small
offscreen image with Vulkan validation enabled. It checks for brightness variation after stepping
feedback and needs a Vulkan runtime and SPIR-V DXC for the rendering portion.

### Reproduce the Milestone 2 review

These commands run the same checks used for the four validation captures. The native heads exit
after capture. On Edge, wait for `Live verification passed` in the console and take a page screenshot.
The console's `Roslyn resources` entry reports page and worker fetches separately; `transferSize`
includes HTTP overhead and is zero on a worker cache hit. The simple HTTP server does not negotiate
precompressed assets.

```powershell
$out = 'artifacts\ShaderToy\M2'
dotnet publish tools\Aibou.ShaderToy\Windows -r win-arm64 --self-contained false -c Release -o "$out\Windows"
dotnet publish tools\Aibou.ShaderToy\Linux -r linux-arm64 --self-contained false -c Release -o "$out\Linux"
dotnet publish tools\Aibou.ShaderToy\Web -c Release -o "$out\Web"
foreach ($backend in 'd3d12','vulkan') {
    $exe = "$out\Windows\Aibou.ShaderToy.Windows.exe"
    & $exe "--$backend" --theme=dark --verify-editor --verify-live "--capture=$out\windows-$backend-dark.png"
    & $exe "--$backend" --theme=light --time=3.5 "--capture=$out\windows-$backend-light.png"
    & $exe "--$backend" --verify-recovery "--capture=$out\windows-$backend-recovery.png"
}
wsl -d FedoraLinux-45 --exec bash -lc 'export AIBOU_DXC_PATH=$PWD/tools/Aibou.ShaderToy/Linux/dxc-wsl; d=artifacts/ShaderToy/M2; app=$d/Linux/Aibou.ShaderToy.Linux.dll; dotnet $app --theme=dark --verify-editor --verify-live --capture=$d/linux-dark.png && dotnet $app --theme=light --time=3.5 --capture=$d/linux-light.png && dotnet $app --verify-recovery --capture=$d/linux-recovery.png'
python -m http.server 18739 --bind 127.0.0.1 --directory "$out\Web\wwwroot"
# Edge: http://127.0.0.1:18739/?theme=dark&verify-live (repeat with theme=light)
```
