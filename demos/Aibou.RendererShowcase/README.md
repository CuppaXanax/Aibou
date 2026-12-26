# Gilt / Lantern Court

Run from the repository root on Windows with D3D12:

```powershell
dotnet run -c Release --project demos\Aibou.RendererShowcase
dotnet run -c Release --no-build --project demos\Aibou.RendererShowcase -- --benchmark --frames 60 --capture
dotnet run -c Release --no-build --project demos\Aibou.RendererShowcase -- --benchmark --1080p --frames 30
dotnet run -c Release --no-build --project demos\Aibou.RendererShowcase -- --mode quality --benchmark --frames 30 --capture
```

Fly the clockwork firefly with **WASD**, hold **Space** to rise, use **Left/Right** to orbit and **Up/Down** to zoom. **G** switches between raster lighting and dynamic transport. **Escape** quits. The window reconstructs 960×540 from jittered 640×360 samples using HDR temporal anti-aliasing. `--1080p` requests native 1920×1080 with TAA. The showcase opts into FXAA after tone mapping to smooth remaining bright edges without filtering the history. `--frames N` also limits windowed runs for smoke tests.

Lighting reprojects the previous pose per hit, shortening history for moving surfaces rather than the entire scene. Three edge-aware à-trous passes at 1, 2 and 4 pixel spacing use local luminance variance to limit wider filtering. The filtered result goes to presentation, not back into the lighting history.

The three-bone character shares its pose between rasterization and dynamic lighting. The court combines toon enamel, textured PBR tiles, hybrid reflections, sun shadows, atmospheric fog, water over planted terrain, and a seeded `Aibou.Vfx` particle emitter driving emissive mesh instances. The lamp follows the character.

`--benchmark` runs offscreen at 480×270 with VSync off. Each case warms up for 12 frames before collecting 60 frames by default. The camera first orbits a frozen pose; then the character, motes and light animate with the camera fixed; finally both move among 480 additional garden instances. Simulation steps at 1/60 s. Nearest-rank p50/p95 measure wall time including scene updates, host tick and a GPU idle wait each frame, not GPU-only time or pipelined throughput. Check the printed device, pass list and GI path for hardware fallbacks.

`--capture` with `--benchmark` writes the last measured frame and one extra motion step (`-next`) per case outside timing to `artifacts\RendererShowcase`, in a mode subdirectory when selected. Used alone, it saves the same temporally reconstructed 960×540 output as the window. Positive GPU timestamps are reported separately from synchronized wall time, including sample counts. The backend reads completed frame slots, so the GPU sample window can lag the CPU window by a few frames.

## 1080p hybrid modes

`--mode` selects a 1920×1080 presentation contract for both the window and the benchmark. Without a mode, `--1080p` retains the original native path tracer for comparison. The targets apply to synchronized wall p95, not just the GI pass.

| Mode | Raster | GI | Indirect segments | New light candidates | Longest refresh | Target ms |
|---|---:|---:|---:|---:|---:|---:|
| `performance` | 640×360 | 160×90 | 1 | 2 | 4 frames | 16.67 |
| `quality` | 960×540 | 320×180 | 1 | 4 | 2 frames | 33.33 |
| `native` | 1920×1080 | 480×270 | 1 | 4 | 2 frames | 50 (33.33 stretch) |
| `cinematic` | 1920×1080 | 1920×1080 | 4 | 8 | 1 frame | 100 |

Use `HybridLightingBudget.Configure1080p(options, HybridLightingMode.Quality)` at renderer initialization or set `RendererOptions.HybridLighting` directly with dynamic lighting enabled. GI history, reservoir storage and tracing dispatch independently of raster and TAA output. Bind a dynamic lighting scene as in `Program.cs`. Leave the budget null for reference transport, including its diagnostic views.

Performance and Native spend their hardware ray budget on GI. Reflections in these modes use screen tracing and environment fallback rather than building a second ray scene. Quality and Cinematic trace fallback rays when Fresnel weight × roughness confidence × uncovered screen weight reaches 8%, fading in over the next 3.125 percentage points. Native-resolution GI uses a five-tap depth/normal-aware cross filter because a bilinear resolve at 1:1 would sample only the center.

Hybrid rendering keeps raster materials, direct light and ambient shading. Each GI receiver reconstructs its first position from raster depth and the jittered camera, then samples a diffuse hemisphere. Reprojected motion vectors, depth, normal and roughness govern history acceptance. New, moving or high-error receivers refresh immediately. Static receivers rotate independently. A sampled segment has one closest-hit ray and at most one visibility ray, excluding transparent/back-face retries and the separate reflection pass. Light selection combines uniform local/sun candidates with a reweighted temporal reservoir; budgets of four or more also consider an adjacent previous-frame reservoir. One selected light receives a visibility test when shadowed.

Cinematic stores surviving paths in fixed pixel slots between bounce dispatches with UAV barriers; inactive lanes return early, not compacted indirect dispatches. The final joint bilateral resolve leaves unsupported pixels untouched. This is a biased preview: emitted light is sampled on hits, secondary transport is diffuse, bright samples are clamped, and the primary tint is estimated from raster HDR rather than exact material albedo. It is not a replacement for reference integration.

## D3D12 measurements, December 26 2026

Release, Windows ARM64, `GpuPathTracing`. Each pair is **p50 / p95 ms**, nearest rank, 12 warmup + 30 measured frames per preset case (12 measured for the original native reference). GPU values are queue timestamps; they are not additive with synchronized wall time. No dropped draws were reported; animated preset cases recorded 30/30 GPU refits. No native Vulkan measurement.

| Mode | Motion | Wall | GPU frame | GPU DynamicLightingPass | GPU HybridReflectionTracePass |
|---|---|---:|---:|---:|---:|
| Original native | camera | 238.20 / 264.97 | 242.14 / 264.07 | 192.86 / 208.60 | 29.82 / 37.27 |
| Original native | character | 249.02 / 271.33 | 249.45 / 257.67 | 189.88 / 194.40 | 29.52 / 36.84 |
| Original native | dense | 519.69 / 556.02 | 526.43 / 555.16 | 438.03 / 463.79 | 50.11 / 65.31 |
| Performance | camera | 11.05 / 15.01 | 10.47 / 14.19 | 0.20 / 0.28 | 0.22 / 0.30 |
| Performance | character | 12.62 / 16.02 | 12.62 / 15.40 | 0.38 / 0.39 | 0.18 / 0.20 |
| Performance | dense | 14.64 / 16.12 | 14.08 / 15.16 | 0.48 / 0.50 | 0.19 / 0.20 |
| Quality | camera | 15.44 / 18.48 | 14.72 / 18.22 | 0.38 / 0.48 | 5.96 / 7.15 |
| Quality | character | 20.44 / 23.66 | 20.43 / 23.55 | 0.52 / 1.08 | 4.90 / 6.20 |
| Quality | dense | 24.76 / 28.07 | 24.05 / 27.18 | 0.66 / 0.71 | 6.64 / 9.57 |
| Native | camera | 21.56 / 23.65 | 20.62 / 22.70 | 1.00 / 1.06 | 1.13 / 1.64 |
| Native | character | 23.81 / 25.33 | 23.17 / 26.66 | 1.13 / 1.61 | 1.13 / 1.15 |
| Native | dense | 27.87 / 29.71 | 27.28 / 29.63 | 1.43 / 2.10 | 1.02 / 1.04 |
| Cinematic | camera | 64.30 / 70.27 | 62.89 / 68.85 | 28.14 / 29.27 | 15.35 / 20.61 |
| Cinematic | character | 69.20 / 75.51 | 68.35 / 74.65 | 28.01 / 28.96 | 14.72 / 19.62 |
| Cinematic | dense | 95.86 / 99.69 | 94.67 / 99.42 | 43.60 / 45.95 | 21.06 / 24.72 |

All four presets met wall p95 in these short runs, including Native's 33.33 ms stretch goal. Performance previously reached 20.67 ms in a 12-frame sample. Cinematic's dense case has only 0.31 ms of headroom. These results do not establish sustained throughput or parity with the original native tracer.

**Image and motion check.** Compared 1920×1080 RGB captures with the original `--1080p` path at identical simulation steps using `--frames 12 --capture`. Each cell shows mean absolute channel error on the last measured frame / mean absolute error of the signed next-frame change, in 8-bit code values. This is a short motion check, not a guarantee of stability.

| Mode | Camera | Character | Dense |
|---|---:|---:|---:|
| Performance | 10.22 / 4.83 | 9.74 / 1.24 | 11.59 / 7.72 |
| Quality | 10.31 / 5.25 | 9.65 / 1.18 | 11.64 / 7.76 |
| Native | 10.53 / 5.51 | 9.87 / 0.80 | 11.85 / 8.00 |
| Cinematic | 10.49 / 4.87 | 10.11 / 1.42 | 11.87 / 6.76 |

The firefly, garden and animated wings remain visible, but visual parity is **not** established. Hybrid captures are brighter and show speckling on the glossy floor and pillars. Cinematic's character-only frame changes averaged 1.39 levels after tuning, down from 1.93 versus 0.78 in the original. Mean brightness remained 7.3–9.1 levels above the original in Cinematic.

## Historical hardware measurements (before temporal reconstruction and three-pass filtering)

Release, Windows ARM64, D3D12 `GpuPathTracing`. Each cell is synchronized wall time **p50 / p95 in ms**, not the cost of the lighting pass alone. The two sequences use the same fixed step but different sample counts, so the longer one covers more of the orbit.

| Case | Instances | 480×270, 60 frames | 1920×1080, 30 frames |
|---|---:|---:|---:|
| Moving camera | 214 | 20.253 / 23.439 | 238.629 / 270.087 |
| Animated character | 214 | 27.553 / 30.599 | 241.198 / 253.115 |
| Dense garden, both moving | 694 | 50.193 / 56.783 | 507.000 / 623.329 |

All cases used 16 point lights and one sun. The 3,168 animated triangles remained in the ray scene. Both moving-geometry cases recorded one scene refit and one hardware refit per measured frame; camera-only motion recorded none. All finished with 31 frames of available GPU history (the reporting cap), no omitted instances and no dropped draws on the last frame. This is not an accepted-pixel count. Native 1080p is a stress test on this GPU, not the interactive target.

The water material keeps its raster waves, extinction and foam. Indirect transport sees the underlying surface, not the animated raster displacement. The printed fallback list identifies these material parameters separately from missing or approximated geometry.

## Regression checks

`GiCompletionContractTests.PoseAndTransformRefitReprojectMovingHitsButTeleportAndLightChangesResetHistory` checks previous-pose depth on the CPU. `DynamicLightingMaterialGpuTests` checks rendered color, coverage, shadow and light profiles, then moves a textured card, checks its newly covered and vacated pixels and forces a history reset and scene rebuild. To run the hardware case on Windows:

```powershell
dotnet test tests\Aibou.IntegrationTests -c Release --filter "FullyQualifiedName~DynamicLightingMaterialGpuTests&DisplayName~d3d12"
```
