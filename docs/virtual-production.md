# Virtual production: integration plan

Baseline `1ea017f`, before implementation. [Contracts](adr/ADR-0018-virtual-production.md).
See also the [proposed geometry-guided 2D animation pipeline](adr/ADR-0019-geometry-guided-2d-animation.md).
Inventory is a dependency and public-surface audit, not certification of every method.
All 47 source projects have shipped/unshipped API files. Exact evaluated edges live
in `AssemblyLayeringGuardrailTests`; `src/Directory.Build.props` applies analyzers.

## Capability matrix

| Area | Reuse and existing evidence | Required delta (not implied by reuse) |
|---|---|---|
| Host | Abstractions, Core, Runtime, GameApplication, Extensions.Hosting, Development; HostingP0, hot reload and application tests | Isolated preview, rational addressing and prepared replacement |
| Authoring | ComponentModel, Content, Components.Generator, Cooker; metadata tests, AotSmoke | Versioned sequence/take codecs and validated typed rebinding |
| Animation | AnimationTimeline, TimelinePlayer, curves, Animation.Rigging ControlRig, procedural feet, IK, SpringBoneSolver; AnimationAdvanced, ControlRig, SkinningAndInstancing | Shot composition, checkpoint replay, VRM bindings and take baking; float cue playback alone is not an exact clock |
| Motion capture | `Aibou.Animation.MotionCapture.Core` exact source/session mappings, bounded pose queue, OSC/VMC decoder, desktop UDP receiver and jitter/reorder diagnostics, versioned take codec; `Aibou.Animation.MotionCapture` prepared humanoid/ARKit mapping, pose replay, and actor-isolated session-tick audio reads; loopback, unit and integration fixtures | Browser UDP relay, trim/bake and render packaging, production-grade audio codec/mixer integration, and application/world bridge remain host-owned |
| Physics | Physics, Plugin.Jolt CreateSoftBodyCloth builds pinned grid, faces and compliance constraints and retains shared settings; JoltPortalPhysics | Verify garment attachment, deformation transfer and reset/replay before changing solver. Box2D, DotRecast and Navigation are not capture dependencies |
| Graphics | Rendering CameraState/RenderView, RenderGraph recipes, Shaders and generator, Rhi, D3D12/WebGpu readback, Vfx; cinematic post, multi-view, recipe and material E2E | Lens rigs, cut-aware accumulation, layer graph, fenced pass extraction. Post effects are not a sequencer |
| Drawing | Drawing, Drawing.Software/Gpu, Surfaces, UI, Plugin.Avalonia; W3 `Aibou.Animation.Vector` supplies nested symbols, path morph/trim, dash and glyph animation, rigs, scripts, SVG/Lottie subsets and parallax. Software SVG seek runs in WASM. | Mesh deformation, full authoring-format coverage and identical desktop-window/WebGPU/texture playback are not certified |
| Sound | AudioMixer, Audio.Windows/Web, LevelAudioUiIntegration | PTS, bounded transport, stems and offline mux; no implied browser codec |
| Scene | World, World.Rendering, Levels, Levels.Physics/Rendering; streaming and prefab tests | Optional prepared spawn, restore and camera adapters only |
| Platform | Platform, Input, Platform.Windows/Web; WebPlatformAndWebGpu, browser starter | Browser parity probes for drawing, explicit negative provider tests |
| Out of path | Networking, Networking.Lockstep/Physics/Sharding and World.Networking | Do not require replication or lockstep to replay a take |
| Gates | GameTest, GameTest.Rendering/World, Analyzers/CodeFixes, UnitTests, IntegrationTests, GameApplication.Tests, Benchmarks/Core, browser suite | Extend existing gates per assembly, not a parallel test host |

Playground Studio/Avatars and Shared AnimeMToon/Drawing showcases are integration
references; Bellhop is a game workload. Hosting, GameApplication, ReferenceApp,
WebDemo and Jam Windows/Web exercise optional composition, not film export.
Keep these consumers unchanged unless explicitly integrating. Local VRMs are not
tracked fixtures; require an explicit avatar path for the flagship.

## Dependency graph and ownership

Arrows point to allowed dependencies, not automatic registration. Integrator
owns Core time, solution, evaluated graph, common smoke/perf gates and final CLI.

```text
W1 Cinematics -> Animation -> Core
W2 Media -> Core                     Plugin.FFmpeg -> Media
W2 Compositing -> Media + Surfaces + Drawing + Drawing.Gpu + Rhi
W2 Cinematics.Movie -> Core + Audio
Production sample -> Cinematics + Cinematics.Movie + Compositing + Plugin.FFmpeg
                  + Animation.Vector + Animation.MotionCapture + Drawing.Software
                  + D3D12 + GameTest.Rendering
W3 Animation.Vector -> Animation + Drawing
W4 Animation.MotionCapture -> Animation + Animation.MotionCapture.Core -> Core
optional application bridges -> above + Rigging / Rendering / World / Levels / Vfx
```

## Stages and exit evidence

0. Land time and ownership contracts first. Separate worktrees own distinct
   assemblies, API files, focused unit/integration files, samples and manuals.
1. In parallel build W1 nested sequence, binding, blend, event and restore;
   W2 timed buffers and formats; W3 artwork, symbols and draw evaluation;
   W4 buffered tracking, calibration, OSC/VMC and portable takes.
2. Integrate W1 camera rigs, reload, simulation replay and adapters; W2 codecs,
   GPU plates, linear premultiplied compositing, named passes, headless sampling,
   cancellable resumable manifests and audio; W3 rigs, scripts, SVG/Lottie subset,
   text and masks; W4 multi-actor retarget, dialogue, bake and round-trip export.
3. Prove arbitrary seek equivalence, nested multicamera VRM and lighting;
   theater playback, illustrated composite, resumed frame hashes, synchronized
   movie at 1080p, 4K and portrait; rigged symbols, typography, interactive UI
   and parallax paths on desktop/browser/texture; two performers recorded live,
   replayed offline on another set and recut without capture hardware.
4. Author, preview, edit and export an original Sweet Roll Academy opening via
   C# and CLI using Seed-san for development. Reserve Moira for independent
   Wave 5 validation. No editor or external DCC required.

For each stage require Release warnings-as-errors, API diff, analyzer and
layering gates, unit and cross-assembly tests, repeated independent host disposal,
NativeAOT publish/run, zero warmed allocation probes, runnable sample with
observed output and public docs. Preserve RenderingCompositionTests (<1 MiB,
zero 3D requests and warmed allocation floor). Exercise saturation, cancellation,
failed publication and delayed GPU fences. Record hardware, copy cost, codec
license, unsupported passes and browser results separately; unrun is not pass.

## Integrated scope versus wave acceptance

The runnable samples are development proofs, not certification of application
parity. In particular, the production sample is a two-second shot study, not a
finished opening. Keep this distinction when selecting a backend or planning a
shoot.

| Workstream | Available to a C# caller | Still outside the demonstrated workflow |
|---|---|---|
| [Cinematics](cinematics-wave1.md) | Typed curves and timelines, nested shots, events, lens data, static/look-at/orbit/dolly cameras, reload, checkpoint reconstruction and spawn lifetime | Full track families and subsystem adapters, crane/handheld rigs, and physical exposure/focus rendering |
| [Media](media.md) | Bounded owned samples, indexed video, timed PCM, PNG sequence encoding and FFmpeg mux | Efficient long-GOP random access, native live transport plugins, browser codecs and a managed HDR playback path |
| [Composition](compositing.md) | Linear CPU layers and named passes, prepared GPU source-over/additive layers, keyed preview, media plates | GPU-native key/filter graph, hardware decoder interop and general HDR GPU blending |
| [Movie](movie-export.md) | Headless samples, named camera/pass jobs, cuts, history, resume, PNG/HALF EXR and stereo WAV | A named job does not create a renderer attachment. The avatar evaluator publishes beauty only, not geometry depth, normals, velocity, object IDs or isolated audio stems. |
| [Vector](animation-vector.md) | Prepared paths and glyphs, symbol clocks, transforms, parallax, frame scripts, rig and state-machine APIs, software browser probe | General mesh skinning and equivalent interactive desktop, browser and world-texture demos |
| [Capture](animation-motion-capture.md) | Bounded OSC/VMC loopback, actor-isolated take replay, session-aligned audio and VRM portrait binding | Hardware multi-performer session, editing/baking, Blender/Unreal round trip and integrated cloth/foot/rig replay |

## Headless avatar probe

On Windows 10+ with the local development asset, from the repository root:

```powershell
dotnet run -c Release --project samples\Aibou.Samples.Production -- assets\Seed-san.vrm artifacts\vp-preview
```

This sample selects the software D3D12 adapter and standard 3D recipe explicitly.
It writes `rest.png`, `turn.png` and `blink.png` at 480x270, rejects blank or
unchanged poses, then compares the restored pose byte for byte. The backpack
joint is sample pose data. A head and either a combined blink morph or both
eye blink morphs are required. The portrait uses a cold seek for each pose,
not continuous spring simulation. One synchronous RGBA8 readback transfers
518,400 payload bytes per pose, excluding row padding and driver staging.
No window or screen capture is involved. This is not a browser rendering test.

For material lookdev, per-slot profile A/B stills of any VRM or PMX (no blink
needed) and the `--targets`/`--profile` movie options, see
[toon-profiles.md](toon-profiles.md#production-sample-lookdev).

## Editable two-shot production sample

On Windows with `ffmpeg` and `ffprobe` on PATH, use separate output directories
for each job. No editor, window or capture device is involved.

```powershell
$sample = 'samples\Aibou.Samples.Production'
$avatar = 'assets\Seed-san.vrm'
dotnet run -c Release --project $sample -- $avatar artifacts\dusk preview
foreach ($preset in '1080p','portrait','4k') {
    dotnet run -c Release --no-build --project $sample -- $avatar "artifacts\dusk-$preset" $preset artifacts\dusk\sequence.json
}
```

The preview authors `sequence.json` on first run. Copy it, edit the nested
`head.yaw` or `face.blink` keys, light intensity or camera rigs, then pass the
edited file as the final argument with a **new** output directory. This sample
expects two seconds at 48,000 ticks/s with a cut and audio cue at one second.
Rerunning the same job verifies frame hashes before resuming. Changed inputs
are not silently mixed with earlier frames. Outputs are `frames\frame_*.png`,
a WAV and manifest under `frames`, and `portrait.mp4` (H.264/AAC).

For a high-quality 1080p delivery from the same edit:

```powershell
dotnet run -c Release --project $sample -- $avatar artifacts\seed-hq 1080p-hq artifacts\dusk\sequence.json
```

`1080p-hq` is shorthand for `1080p --scale 2 --spatial 2 --temporal 1
--crf 15 --preset slow`. Each output frame combines two spatially jittered
4K renders (eight samples per delivery pixel) without adding motion blur.
Pass any overrides **after** the optional sequence, take and actor. For
example, `--temporal 2` adds two shutter times, doubling the render work.
Use `--bitrate 12000000` instead of CRF for a target of 12 Mbit/s. Sampling
changes require a fresh output directory; encoding settings alone do not.

For a lossless review still, append `--frame N` (zero-based, 0–47) to
any movie preset. This evaluates the same shot clock and sampling pattern
without encoding an MP4. For example, to inspect the close-up:

```powershell
dotnet run -c Release --project $sample -- $avatar artifacts\dusk-close 4k artifacts\dusk\sequence.json --frame 36
```

The sample fits the SVG to the render dimensions **before** curve flattening,
including the `--scale` multiplier. It caches cropped, antialiased plates by
parallax depth, with extra width for the pan. A lit gold strand moves through
the same depth buffer as the avatar; it is not part of the title strip.
The key and warm backlight follow the painted sunset palette, and the
composite receives a common dusk grade. Use a new directory for renders
from this revision rather than resuming an older sample manifest.

The 24 fps evaluator samples full-shutter midpoints on the shared rational
clock. It measures the empty unvignetted stage after tone mapping, keys that
color in linear RGB, then combines the avatar with the moving SVG set and a
separate animated title strip. This is a display-referred preview: matching
wardrobe colors can key out too. It does not extract a scene-linear HDR pass
or a geometry matte. Each readback transfers `width * height * 4` bytes before
CPU conversion and composition (33,177,600 bytes at 3840x2160). Drawing targets
are reused, while offline canvases, file output and encoding may allocate.

To recut an actor on this set without a tracker, generate the synthetic fixture
and pass a take and optional actor ID after the sequence:

```powershell
dotnet run -c Release --project samples\Aibou.Samples.MotionCapture -- artifacts\portrait.aiboutake
dotnet run -c Release --project $sample -- $avatar artifacts\dusk-take preview artifacts\dusk\sequence.json artifacts\portrait.aiboutake Seed-san
```

The portrait adapter samples local head, neck and torso rotations against the
avatar's rest translations. Authored yaw is additive and blinks use the larger
of the recorded and authored weights. The fixed framing ignores root motion,
limbs and other facial channels. Only the selected actor's 48 kHz mono/stereo
tracks enter the mix. The fixture uses a synthetic cue at 0.5 s, not speech.
Supply the same take and actor on resume. Changing the actor, take, artwork,
sequence, size or avatar needs a separate output directory.

See [sequencing](cinematics-wave1.md), [media and codecs](media.md),
[composition](compositing.md), [vector animation](animation-vector.md) and
[performance takes](animation-motion-capture.md) for standalone entry points.

## Embedded browser gate

With `wasm-tools` and Edge or Chrome:

```powershell
$repo = 'C:\path\to\aibou'
$game = 'C:\Games\Smoke'
dotnet publish "$repo\tests\Aibou.Production.Browser" -c Release -warnaserror -o "$repo\artifacts\vp-browser"
Push-Location $game
dotnet tool restore
dotnet tool run aibou -- browser smoke "$repo\artifacts\vp-browser\wwwroot" --mode production
Pop-Location
```

The generated jam project's local tool manifest resolves `aibou`.

The embedded WASM app draws the desktop SVG fixture through Drawing.Software,
changes parallax, restores the original pixels and checks the real process
provider throws `PlatformNotSupportedException`. This does not certify WebGPU,
native file access, live UDP input, or browser movie encoding.

## Wave 2 headless movie scheduler

The current Wave 2 scheduler and image/WAV output surface is documented in
[movie-export.md](movie-export.md). It intentionally accepts a caller-owned
sample evaluator and AudioMixer; the production CLI wires the other optional
assemblies together outside the scheduler. Unit/integration evidence
exercises PNG, EXR, exact-rate WAV, cuts, supersampling, resume validation, and
sequential batch exports.
