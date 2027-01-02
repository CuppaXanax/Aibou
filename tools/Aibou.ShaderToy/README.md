# Aibou ShaderToy — foundation gate

This is a rendering and editing proof, not the live compiler. The editor is an editable scratch
buffer; the animation uses the build-time C# shader in `Shared\Aurora.cs`. A real overlay popup sits
above it. Resize the window and edit text while watching the animation. Desktop `--verify-editor`
routes text through AvaloniaEdit, checks undo and redo and leaves the edit visible. This is not an
OS keyboard or IME test.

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
The browser console lists the WASM resources and loaded managed assemblies. The native libraries
are statically linked: inspect `emcc-link.rsp` and `pinvoke-table.h` under
`tools\Aibou.ShaderToy\Web\obj\Release\net11.0-browser\wasm\for-publish`. Browser engine internals
are not part of the app's WASM module inventory.

### Diagnostics and tests

Desktop stdout lists adapter, scale, managed assemblies and native modules after presentation. Check
the logs **and** published files for Skia. Use fresh output folders to avoid leftovers.

```powershell
Get-ChildItem artifacts\ShaderToy -Recurse -Filter '*Skia*'
dotnet test tests\Aibou.IntegrationTests --filter 'FullyQualifiedName~DrawingGpuE2ETests'
dotnet test tests\Aibou.UnitTests --filter 'FullyQualifiedName~AssemblyLayeringGuardrailTests'
```
