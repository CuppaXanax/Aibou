# Procedural characters

For a task sequence see the [Jam character guide](../templates/Jam/characters.md).

## Compiled characters

On Windows, `dotnet run --project samples\Characters\Pilot.Game` builds, cooks
and opens the walking Pilot. Add `-- --smoke` to close after 120 ticks.
Open `samples\Characters\Pilot.Game` as the VS Code workspace, or select
`Pilot.Game` as the Visual Studio startup project in `Aibou.slnx`, then F5.

`[CharacterModel("Pilot")]` marks a public static, non-generic, parameterless
`AnimeCharacter` method on a public top-level non-generic type. Its identifier
is the stable key: `Aibou.Generated.Characters.Pilot` is a `CharacterAsset`
for `Models/Pilot.aibouchar`. Renaming the method does not change that URI.
The SDK's Roslyn generator emits descriptors and typed references, never geometry.
`AibouModelAssembly` outputs are compiler aliases, **not** deployment references.
The host gets the typed API; code in a separate shared game project can take a
`CharacterAsset` parameter. Use the same package version for host, authoring and
SDK. The source checkout uses explicit generator project references instead.

The desktop cooker reads assembly metadata via `--shader-assemblies` for both
Windows and web. Only build trusted projects: a cache miss executes C# with
the build user's permissions. Models use normal cooker slots (`--jobs` or
`AibouCookJobs`, default processor count); carve and hard-surface batches share
the same budget. User-created threads are not managed. Keep inputs deterministic
and embed resources in the authoring assembly. The cache hashes the DLLs beside
each builder including copy-local dependencies, plus normal target, configuration,
format version and asset path. A game-only edit can invoke the cooker but reuses
the model object. All models sharing a builder directory invalidate together;
external files, environment variables and native dependencies outside it aren't
tracked. Use separate output directories for independent characters.

The versioned character record holds the binary mesh (LODs, meshlets, skin,
morphs), skeleton, spring settings, RGBA8 atlas, landmarks and shade tints.
Load with `CharacterAsset.LoadAsync` using `MultiPakContentProvider` on desktop
or `WebBundleContentProvider` on web. Registration and motion are unchanged.

`Glb` and `Vrm` on `CharacterModel` default to false. VRM additionally requires
`Author` and an absolute `License` URL for `meta.otherLicenseUrl`, in addition to
the standard VRM 1 license. The sample opts in. Outputs are local sidecars in
`obj\aibou\cook\<target>\<configuration>\exports`, not game assets. Clear the
cook directory to regenerate manually deleted exports. Both formats contain
LOD zero, vertex colours, four skin weights, rest rig and morphs. VRM adds
humanoid mappings, custom morph expressions and spring chains. Each simulated
joint needs a child tip. These are not visual replicas: no anime shader,
outlines, dynamic face atlas, blink/smile or procedural walk. The custom
expressions are the authored geometry corrections, not facial presets.
The engine can reimport both formats; this isn't third-party VRM certification.

## Studio

From the repository root, using the pinned SDK:

```powershell
dotnet run --project samples\Characters\Pilot -- --view face0 --preview
```

For engine pictures on Windows 10+ with a D3D12 adapter, use:

```powershell
dotnet run --project samples\Characters\Pilot -- --gpu --view face --out artifacts\pilot-proof --sheet $sheet
dotnet run --project samples\Characters\Pilot --no-build -- --gpu --view full --supersample
dotnet run --project samples\Characters\Pilot --no-build -- --gpu --view details --supersample
dotnet run --project samples\Characters\Pilot --no-build -- --gpu --view full --parade --out artifacts\parade
dotnet run --project samples\Characters\Pilot --no-build -- --view poses
dotnet run --project samples\Characters\Pilot --no-build -- --view walk --size 900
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
  CPU shots supersample each axis twice. GPU stills use TAA over 12 frames;
  `--supersample` also doubles each axis before resolving in linear light.
  `--blink` and `--smile` take 0–1.
- `full` covers `front`, `side`, `back`, `right` and `quarter` (30°).
  `details` covers `hands`, `gear`, `boots` and `chest`. `--parade` adds
  shoulder pads, a cravat and a belted sabre with scabbard. Choose a separate
  output directory to retain both outfits.
- `poses` renders idle, wave, reach and spread. `walk` runs two in-place
  walking studies, first at near full height then approximately 46 pixels
  tall. Both use the same device and skinned actor. Each reports the LOD
  selected by the renderer, base triangles (not pass totals) and timing as
  below; eight captures come from the replay. These views require D3D12.
- `--view live` runs a moving camera, animated head, lid closure, smile and
  changing directional light. After 24 warmup frames, it times 120 native-size
  frames and replays that motion for five `liveNNN.png` captures. CPU tick
  includes animation, command submission and fence wait (also printed
  separately); GPU cost comes from the device's delayed timestamp queries.
  No capture or file writes are in the measured loop.
- `--rebuild head`, `hair`, `body`, `coat`, `boots`, `gear` or `parade` forces one part.
  Normally the sample hashes embedded C# inputs; edit a table and rerun.
  `--lod` (implicit for `walk`) builds and caches the engine's four LODs
  and meshlets per part. Ordinary stills skip simplification. The local cache
  uses the engine mesh codec, not registered content handles. Authoring library
  revisions and preview mode participate in each key.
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
   eyelash strokes and eye dimensions. `CharacterBuilder.Build` joins parts,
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

## Fitting clothes and equipment

`Aibou.Modeling.Anime` owns head, hair, face art and body construction.
`DressForm` uses metres, positive X for the character's left, and a relaxed
arms-down bind pose. Torso rows are `(height, radiusX, radiusZ, centreZ)`;
paired sections are `(height, centreX, radiusX, frontZ, backZ)`. Finger
paths are wrist-relative, ordered from knuckle to tip. Use the same
`form.Skeleton(shape.Pivot)` hierarchy for every `Wardrobe` part.

`Halter`, `Breeches`, `Gloves`, `Sleeves`, `Coat`, `Boots`, `Belt` and
`Holster` layer measured sections on that rig. `ShoulderPads`, `Cravat`
and `Sabre` mount at the upper arms, torso and hips. `Finish` collects one
cacheable part. See `Body.cs`, `Uniform.cs` and `PilotModel.cs` for the
measured inputs, colour choices and assembly. `PilotModel.Build()` is
the parameterless, file- and device-independent path including LODs. Its
`AnimeCharacter` contains a mesh, skeleton, atlas, landmarks, shade colours
and spring settings, not functions, host references or live asset handles.

`Aibou.Modeling.HardSurface.Tooling` uses simple counterclockwise XY rings
without a repeated endpoint. Use `Hull`, `Rectangle`, `Circle`, `Offset`,
`Fillet` and `Chamfer` for stock profiles. Offsets are mitered and do not
repair collapsed edges; corner rounds and bevels require convex stock with
clearance. `Extrude`, `Loft` and `Bevel` cap along Z; `Sweep` follows a
path with a transverse up vector, `Revolve` turns radius/height about Y,
and both leave their ends open. `Box`, `Cylinder`, `Torus` and `Transform`
provide fitted hardware. Compose `Block`, `Cut`, `Intersect`, `Shell` and
`Solids.Union` as fields, then call `Solids.Carve`. These are sampled field
booleans, not exact mesh booleans. For independent operations use `Batch`;
both `Batch` and `Carve` default to all available processors and accept
`workers:`. Pass thread-safe functions.

## Live use

Add content, animation and Standard rendering to the host, then register the
generated surface once. `GpuStudio` uses the same actor as a game:

```csharp
renderer.Materials!.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module);
using var actor = new AnimeActor(character, content, animation, renderer.Scene);
// Before each host tick, in character space:
actor.Update(directionToCamera, headRotation, blink, smile);
// Or drive the body and secondary chains as well:
actor.Animate(directionToCamera, headRotation, AnimePose.Walk, phaseInCycles,
    deltaSeconds, worldWind, blink, smile);
```

The actor retains its mesh, material, skeleton and atlas until disposal.
`Aibou.Rendering.Anime` has no dependency on the modeling projects.
The runtime consumes the compiled assets. `AnimeMotion` resolves the
22 standard roles with `HumanoidAvatarMap` and runs `SpringBoneSolver`
on the animated pose. The sample adds 30 finger joints and two spring
segments with their tips. Motion is in place, without ground IK or cloth
collision. The optional study poses assume the relaxed bind orientation.
`Update` restores rest body transforms when leaving `Animate`.

Each portrait update changes the head joint, six morph weights and two instance
rows. The mesh factory and outline pass both apply morphs, then the bounded
`[VertexModifier]` lock-arc correction, then skinning. Profile relief replaces
a view-dependent nose outline mask; the chin's vertex alpha stays fixed.
`Custom0` carries profile, slant, blink and smile. `Custom1` holds normalized
landmarks, `Custom2` the skin tint and `Custom3` the cloth tint and world yaw.
The independent `Custom0` texture holds open and closed artwork. UV warping
approximates intermediate expressions; it does not redraw individual curves
or simulate independently tracked pupils. The lighting uses a broad head
plane for key response and a restrained shadow contribution on drawn features.

Source: [Anime Pilot](https://github.com/andrewtdiz/anime-pilot), Andrew
DiZenzo, MIT; see [third-party notices](../THIRD-PARTY-NOTICES.md).
