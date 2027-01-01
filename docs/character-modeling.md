# Procedural character proofs

From the repository root, using the pinned SDK:

```powershell
$env:DOTNET_PROCESSOR_COUNT = '2'
dotnet run --project samples\Characters\Pilot -p:BuildInParallel=false -p:NuGetAudit=false -- --view face0 --preview
```

For engine pictures on Windows 10+ with a D3D12 adapter, use:

```powershell
dotnet run --project samples\Characters\Pilot -p:BuildInParallel=false -p:NuGetAudit=false -- --gpu --view all --out artifacts\pilot-proof --sheet <local-bust-sheet>
```

`--gpu` uses the Standard forward renderer, real material bindings, a
directional shadow, hull outlines and `GameTestVisualCapture` without a window.
It keeps the device alive across views. Exposure is one and the filmic curve
is disabled to retain the painted colours. The default CPU proof is for fast
iteration, not a pixel-identical copy. Both routes share the same cameras,
artwork, measurements, mesh cache and comparison layout.

For a local overlay append `--sheet <path-to-1-bust-turnaround.webp>` (or
the converted PNG). WebP conversion uses `ffmpeg` on `PATH`. Drawings are
**not** distributed with the MIT source. Keep them and all comparisons under
ignored `artifacts\`, never in source control. The output defaults to
`artifacts\pilot`; `--out` selects another local folder.

- `--view face` takes 0, 30, 45, 60, 75, 90 and -45 degree shots. Select
  `face-45` etc. individually. `bust`, `full`, `turn` (0–150° every 5°)
  and `all` (except `turn`) are also available. `--size` sets square resolution.
- `--preview` halves most tessellation and disables CPU supersampling. Normal
  CPU shots supersample each axis twice. GPU shots use TAA over 16 frames.
  `--blink` and `--smile` take 0–1.
- `--rebuild head`, `--rebuild hair` or `--rebuild body` forces one part.
  Normally the sample hashes embedded C# inputs; edit a table and rerun.
  Cache entries are local vertex/index streams, not cooked assets. The
  modeling assembly version and preview mode participate in each key.
- A comparison PNG contains the aligned crop, photograph, then a 50% overlay.
  Compare the silhouette width at eye level (positive means too wide) and
  mean absolute RGB difference. The sheet only supplies front, three-quarter,
  profile and back. Other views deliberately reuse the closest drawing,
  mirroring three-quarter for negative yaw. Do not interpret those errors
  as pixel-accurate targets. The crop assumes the original 2000×1125 sheet.

## Making another character

1. Start with a drawing scale and named landmarks. In the sample, `Skull`
   holds sections in metres, `Features` holds paths in front-plane millimetres,
   and `Locks` holds the hair measurements. None of these tables is in the SDK.
2. Use `Aibou.Modeling.Forms.Table` to interpolate increasing keys. Build
   a negative-inside `Field`, combine it with `Solids.Union`, and call
   `Solids.Carve` with a padded box. Fields must be thread-safe. The default
   uses two workers and stable slice order. Use `Forms.Grid`, `Ribbon` and
   `Tube` for sheets, locks and piping. `Seams.Trace` follows zero contours;
   `Hem` builds tubes on them. `Forms.Join` combines generated parts.
3. Set linear vertex RGB, outline weight in alpha, `(AnimeKind, openness)`
   in UV1. `ContactShade.Bake` reduces openness against a blocker field.
   `Rig.Add` takes model-space joint positions in parent-first order;
   `Rig.Bind` keeps the four strongest influences. `Forms.Model` takes a
   publishing callback for real content handles; it does not invent asset IDs.
4. `Aibou.Rendering.Anime.AnimeSurface` is a generated Standard material.
   Register `AnimeSurface.Surface` with `AnimeSurface.Module`. Hair UV0 is
   a comb coordinate and signed distance from a highlight band. Face UV0
   comes from `FaceDrawing.UV`. Bind the sRGB RGBA texture returned by
   `FaceDrawing.Draw` to Custom0. Repaint only when `FaceExpression` changes.
   Contours, palette and eye dimensions belong to the character. Extra strokes
   or polygons can occupy unused parts of the same atlas. This trades
   per-expression CPU work and texture uploads for a bounded fragment shader.
5. `Aibou.Modeling.Studio.PhotoStudio` is an opaque CPU rasterizer, not a GPU
   capture. It calls the same C# `Paint` and `Light` functions used to generate
   HLSL/WGSL, with an explicit CPU decal sampler, a fixed key, full directional
   visibility, depth-based outlines and no scene post-processing. Its optional
   deformation callback lets a proof reshape cheeks and hair for each view.
   `StudioView` uses metres, Y up and positive yaw toward +X. Use `Photo.Crop`
   with your own calibrated landmarks for other drawings.

The sample demonstrates portrait construction, not a finished outfit,
animation rig or runtime character controller. Its body is a blockout.
Source: [Anime Pilot](https://github.com/andrewtdiz/anime-pilot), Andrew
DiZenzo, MIT; see [third-party notices](../THIRD-PARTY-NOTICES.md).
