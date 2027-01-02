# Aibou ShaderToy — live shader loop

`Shared\Aurora.cs` is an embedded **editable document**, not a prebuilt GPU pipeline. After 180 ms
without an edit the compiler translates the latest text with the same Roslyn-based translator used
by Aibou's generator. User C# is never emitted or executed. Desktop translation and native shader
compilation run in the background. Browser translation runs locally in a dedicated module worker
with a second .NET runtime. WebGPU asynchronously validates the candidate pipelines before swap.
An unsuccessful edit leaves the last good shader running; the status line shows the first problem.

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
  current document in tab session storage. External picture data is not embedded.
* Optional `BufferA`, `BufferB`, `BufferC`, `BufferD` run in that order before mandatory `Image`.
  Read `A.SampleLevel(Linear, uv, 0f)` and similarly `B`, `C`, `D`. Earlier passes supply this
  frame; a pass reads its own and later buffers from the previous frame. Unwritten inputs are
  transparent black. Feedback is ping-ponged in RGBA8 and cleared on shader replacement, seek,
  reset and resize. `Noise` is a deterministic 256² texture; **Image** selects `Picture`.
* Pause/play, advance one 1/60-second step, reset, change speed or internal resolution, scrub
  0–120 seconds, toggle fullscreen and save the viewport as PNG from the toolbar. **Stats** toggles
  a frame-time plot; an unavailable GPU clock is not reported as zero. Keep Stats hidden when
  measuring the isolated retained-composition path.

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
Use `http://127.0.0.1:8080/?verify-live` for the edit and feedback check. This skips session autosave.
The browser console lists the WASM resources and loaded managed assemblies. The native libraries
are statically linked: inspect `emcc-link.rsp` and `pinvoke-table.h` under
`tools\Aibou.ShaderToy\Web\obj\Release\net11.0-browser\wasm\for-publish`. Browser engine internals
are not part of the app's WASM module inventory.

### Diagnostics and tests

Desktop `--verify-editor` routes text through AvaloniaEdit and checks undo and redo. `--verify-live`
performs a failing edit, runs four feedback passes and checks the centre pixel on the GPU before
restoring Aurora. `--verify-recovery` explicitly idles a healthy native device and injects a loss
notification; it does not remove the physical adapter. Add `--capture=path.png` to replay the
entire window to an offscreen texture and exit. A readback only occurs on capture or verification.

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
dotnet test tests\Aibou.IntegrationTests --filter 'FullyQualifiedName~DrawingGpuE2ETests'
dotnet test tests\Aibou.UnitTests --filter 'FullyQualifiedName~AssemblyLayeringGuardrailTests'
```

### Reproduce the Milestone 1 review

These commands run the same checks used for the four validation captures. The native heads exit
after capture. On Edge, wait for `Live verification passed` in the console and take a page screenshot.
The console's `Roslyn resources` entry reports page and worker fetches separately; `transferSize`
includes HTTP overhead and is zero on a worker cache hit. The simple HTTP server does not negotiate
precompressed assets.

```powershell
$out = 'artifacts\ShaderToy\M1'
dotnet publish tools\Aibou.ShaderToy\Windows -r win-arm64 --self-contained false -c Release -o "$out\Windows"
dotnet publish tools\Aibou.ShaderToy\Linux -r linux-arm64 --self-contained false -c Release -o "$out\Linux"
dotnet publish tools\Aibou.ShaderToy\Web -c Release -o "$out\Web"
& "$out\Windows\Aibou.ShaderToy.Windows.exe" --d3d12 --verify-editor --verify-live --verify-recovery "--capture=$out\windows-d3d12.png"
& "$out\Windows\Aibou.ShaderToy.Windows.exe" --vulkan --verify-editor --verify-live --verify-recovery "--capture=$out\windows-vulkan.png"
wsl -d FedoraLinux-45 --exec bash -lc 'export AIBOU_DXC_PATH=$PWD/tools/Aibou.ShaderToy/Linux/dxc-wsl; target=artifacts/ShaderToy/M1; dotnet $target/Linux/Aibou.ShaderToy.Linux.dll --verify-editor --verify-live --verify-recovery --capture=$target/linux-vulkan.png'
python -m http.server 18739 --bind 127.0.0.1 --directory "$out\Web\wwwroot"
# Edge: http://127.0.0.1:18739/?verify-live
```
