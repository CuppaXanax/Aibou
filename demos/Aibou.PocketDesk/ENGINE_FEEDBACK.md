# Pocket Desk engine feedback

No engine changes required.

## Questions for future jams

**Procedural meshes and baking.** `Mould.Bake` builds vertices, UVs, normals,
tangents, bounds and CCW indices at startup. `Parts` reuses identical moulds
within one session. Keep that path for iteration. A cooker that could run the
same C# recipe offline, key it by parameters and recipe version, and cache a
normal mesh asset would avoid rebuilding the static shell, controls and carts.
Keep animation transforms and ROM-specific stickers separate from the baked
geometry. Compare startup cost, package size and iteration time on another
demo before deciding which level to bake (mesh, assembly or scene).

**Custom content.** The standard cooker skips `.gb` and `.gbc` because they
have no registered cooker. `IAssetImporter` returns `AibouModelPackage`, not
arbitrary typed data. We copy the two ROMs as loose build/publish content and
use `IContentProvider.OpenReadAsync` plus the demo's cartridge decoder.
Consider an opt-in opaque-file cooker and a typed decoder if more jams need
these formats. Avoid treating all unknown files as publishable assets.

**File drops.** Neither `IWindow` nor the current input state delivers files.
A shared event could carry a display name, length and cancellable stream
opener, with a documented lifetime, rather than requiring a filesystem path.
Keep the same `GameBoyCartridgeImporter.Import` byte decoder for all sources.

* Windows: `Win32Window.WndProc` could receive `WM_DROPFILES` after
  `DragAcceptFiles`, copy names with `DragQueryFileW`, always `DragFinish`,
  then enqueue the result for the game thread. Do not read files or create
  textures in the window procedure.
* Browser: handle `dragover`/`drop` on the canvas in `aibou-platform.ts`,
  prevent navigation, read `DataTransfer.files` asynchronously, and bridge
  bytes through `WebPlatformInterop`. Offer a file input for touch devices.
  No server upload or local path is needed. This assumes an existing web host;
  porting the Windows-only demo is separate.
* In the demo, reject oversize input before copying (8 MiB maximum for these
  mappers), validate the header and mapper before disrupting play, then
  replace the guest cart when the tray is idle. Decide how multiple drops,
  cancellation and errors should behave, and release old label textures,
  instances and physics bodies. Test failed imports while a game is running.

## Runtime integration

* `IAudioDevice` takes complete sounds, not a stream of generated PCM frames.
  `DeskAudio` rotates four 50 ms blocks. This relies on `XAudio2AudioDevice`
  pinning the supplied bytes rather than copying them. Voice starts follow the
  game loop, so a slow frame can leave gaps or overlap. A sample-clocked queue
  with buffer completion and a queued-sample count would also help synthesizers.
* `SurfaceGpuUploader.Sync` gives the demo a stable RHI texture. Binding it
  to a 3D material still requires resolving the material instance and fetching a
  bindless index. A surface-to-material binding that also handles recreation
  would simplify use on props. Pocket Desk uses fixed-size surfaces.
* The LCD and oak use typed material graphs. Window creation, RHI choice and
  Windows audio are confined to the executable's host setup. A browser host
  would need a browser audio sink, input and file adapters, and a physics backend;
  WebGPU has not been validated.
