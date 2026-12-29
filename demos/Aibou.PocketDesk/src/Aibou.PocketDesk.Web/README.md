# PocketDesk Web

Build and publish the browser-WASM host with:

```powershell
dotnet publish demos\Aibou.PocketDesk\src\Aibou.PocketDesk.Web\Aibou.PocketDesk.Web.csproj -c Release
```

Serve the published `wwwroot` over HTTP with WebAssembly threading enabled and the
standard cross-origin isolation headers (`Cross-Origin-Opener-Policy: same-origin`
and `Cross-Origin-Embedder-Policy: require-corp`). The browser loads the default
cartridges as loose HTTP assets. A third cartridge can be loaded from the same
origin with `?cart=Cartridges/YourGame.gb` (or `.gbc`).
Drop a `.gb` or `.gbc` ROM onto the canvas to validate and hot-swap the seated
cartridge; files larger than 8 MiB and unsupported mapper types are rejected.

The Web host references the shared PocketDesk game library, uses WebGPU and
WebAudio, and registers Jolt physics. The Windows host uses XAudio2 and the
Linux host uses SDL3; both also use Jolt physics.
