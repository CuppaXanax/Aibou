# PocketDesk Web

Build and publish the browser-WASM host with:

```powershell
dotnet publish demos\Aibou.PocketDesk.Web\Aibou.PocketDesk.Web.csproj -c Release
```

Serve the published `wwwroot` over HTTP with WebAssembly threading enabled and the
standard cross-origin isolation headers (`Cross-Origin-Opener-Policy: same-origin`
and `Cross-Origin-Embedder-Policy: require-corp`). The browser loads the default
cartridges as loose HTTP assets. A third cartridge can be loaded from the same
origin with `?cart=Cartridges/YourGame.gb` (or `.gbc`).
Drop a `.gb` or `.gbc` ROM onto the canvas to validate and hot-swap the seated
cartridge; files larger than 8 MiB and unsupported mapper types are rejected.

The Web host shares PocketDesk's game and emulator sources, uses WebGPU and
WebAudio, and selects the managed table-bounce implementation instead of Jolt.
The Windows host continues to use XAudio2 and Jolt.
