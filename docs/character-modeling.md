# Procedural character proofs

From the repository root, using the pinned SDK:

```powershell
dotnet run --project samples\Characters\Pilot -- --view face0 --preview
```

For engine pictures on Windows 10+ with a D3D12 adapter, use:

```powershell
dotnet run --project samples\Characters\Pilot -- --gpu --view face --out artifacts\pilot-proof --sheet $sheet
dotnet run --project samples\Characters\Pilot --no-build -- --view live --size 800 --out artifacts\pilot-motion
```

`--gpu` uses the Standard forward renderer, real material bindings, a
directional shadow, hull outlines and `GameTestVisualCapture` without a window.
It keeps one device and skinned actor alive across views. Exposure is one and the filmic curve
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
  CPU shots supersample each axis twice. GPU stills use TAA over 16 frames;
  `--supersample` also doubles each axis before resolving in linear light.
  `--blink` and `--smile` take 0–1.
- `--view live` runs a moving camera, animated head, lid closure, smile and
  changing directional light. After 24 warmup frames, it times 120 native-size
  frames and replays that motion for five `liveNNN.png` captures. CPU tick
  includes animation, command submission and fence wait (also printed
  separately); GPU cost comes from the device's delayed timestamp queries.
  No capture or file writes are in the measured loop.
- `--rebuild head`, `--rebuild hair` or `--rebuild body` forces one part.
  Normally the sample hashes embedded C# inputs; edit a table and rerun.
  Cache entries are local vertex/index streams, not cooked assets. The
  modeling and anime assembly revisions and preview mode participate in each key.
- A comparison PNG contains the aligned crop, photograph, then a 50% overlay.
  Compare the silhouette width at eye level (positive means too wide) and
  mean absolute RGB difference. The sheet only supplies front, approximately
  30°, profile and back. Other views label the nearest drawing as a proxy,
  mirroring three-quarter for negative yaw. Do not interpret those errors
  as pixel-accurate targets. The crop assumes the original 2000×1125 sheet.

## Making another character

1. Start with a drawing scale and named landmarks. In the sample, `Skull`
   holds sections in metres, `Features` holds paths in front-plane millimetres,
   and `Locks` holds the hair measurements. None of these tables is in the SDK.
2. Use `Aibou.Modeling.Forms.Table` to interpolate increasing keys. Build
   a negative-inside `Field`, combine it with `Solids.Union`, and call
   `Solids.Carve` with a padded box. Fields must be thread-safe. The default
   uses all available processors and stable slice order. Pass `workers: n`
   to cap parallelism for a carve. Use `Forms.Grid`, `Ribbon` and
   `Tube` for sheets, locks and piping. `Seams.Trace` follows zero contours;
   `Hem` builds tubes on them. `Forms.Join` combines generated parts.
3. Set linear vertex RGB, outline weight in alpha, `(AnimeKind, openness)`
   in UV1. `HeadShape.ShadeFringe` bakes a contact shadow from the bangs.
   `Rig.Add` takes model-space joint positions in parent-first order;
   `Rig.Bind` keeps the four strongest influences. `Forms.Model` takes a
   publishing callback for real content handles; it does not invent asset IDs.
4. `HeadShape` takes skull sections (height, half-width, front, back, centre,
   exponent) in metres and cheek limits (absolute X, eye and lip depths)
   in millimetres. `HairStyle` takes a cap and optional `HairFringe`,
   `HairLocks` and `HairCurtain`. Omit parts that do not fit the design.
   Each highlight patch has two horizontal limits, then three upper and
   three lower heights in mm. `FaceDrawing` owns the face palette, paths,
   eyelash strokes and eye dimensions. `AnimeCharacter.Build` joins parts,
   creates the skeleton, bakes the morph deltas and paints two atlas layers.
5. `Aibou.Modeling.Studio.PhotoStudio` is an opaque CPU rasterizer, not a GPU
   capture. It calls the same C# `Paint` and `Light` functions used to generate
   HLSL/WGSL, with an explicit CPU decal sampler, a fixed key, full directional
   visibility, depth-based outlines and no scene post-processing. Its optional
   deformation callback lets a proof reshape cheeks and hair for each view.
   `StudioView` uses metres, Y up and positive yaw toward +X. Use `Photo.Crop`
   with your own calibrated landmarks for other drawings. `PortraitStudio`
   handles named views and CLI options; `DrawingSheet` maps measurements
   to sheet columns. Embed the source tables as resources and name each
   part's dependencies in `StudioParts.Build` as in the Pilot project.

## Live use

Add content, animation and Standard rendering to the host, then register the
generated surface once. `GpuStudio` uses the same actor as a game:

```csharp
renderer.Materials!.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module);
using var actor = new AnimeActor(character, content, animation, renderer.Scene);
// Before each host tick, in character space:
actor.Update(directionToCamera, headRotation, blink, smile);
```

The actor retains its mesh, material, skeleton and atlas until disposal.
Each update changes the head joint, five morph weights and two instance
rows. The mesh factory and outline pass both apply morphs, then the bounded
`[VertexModifier]` lock-arc correction, then skinning. Profile relief replaces
a view-dependent nose outline mask; the chin's vertex alpha stays fixed.
`Custom0` carries profile, slant, blink and smile. `Custom1` holds normalized
landmarks, `Custom2` the skin tint and `Custom3` the cloth tint and world yaw.
The independent `Custom0` texture holds open and closed artwork. UV warping
approximates intermediate expressions; it does not redraw individual curves
or simulate independently tracked pupils. The lighting uses a broad head
plane for key response and a restrained shadow contribution on drawn features.

The sample demonstrates portrait construction, not a finished outfit,
full-body animation rig or locomotion controller. Its body is a blockout.
Source: [Anime Pilot](https://github.com/andrewtdiz/anime-pilot), Andrew
DiZenzo, MIT; see [third-party notices](../THIRD-PARTY-NOTICES.md).
