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

Performance and Native spend their hardware ray budget on GI. Reflections in these modes use screen tracing and environment fallback rather than building a second ray scene. Quality and Cinematic retain hardware fallback rays for reflections. For comparison, before this change the Native reflection trace alone took 27.88–40.23 ms p50 across the three cases on Windows ARM64, versus 1.05–1.44 ms for GI.

Hybrid rendering keeps raster materials, direct light and ambient shading. Each GI receiver reconstructs its first position from raster depth and the jittered camera, then samples a diffuse hemisphere. Reprojected motion vectors, depth, normal and roughness govern history acceptance. New, moving or high-error receivers refresh immediately. Static receivers rotate independently. A sampled segment has one closest-hit ray and at most one visibility ray, excluding transparent/back-face retries and the separate reflection pass. Light selection combines uniform local/sun candidates with a reweighted temporal reservoir; budgets of four or more also consider an adjacent previous-frame reservoir. One selected light receives a visibility test when shadowed.

Cinematic stores surviving paths in fixed pixel slots between bounce dispatches with UAV barriers; inactive lanes return early, not compacted indirect dispatches. The final joint bilateral resolve leaves unsupported pixels untouched. This is a biased preview: emitted light is sampled on hits, secondary transport is diffuse, bright samples are clamped, and the primary tint is estimated from raster HDR rather than exact material albedo. It is not a replacement for reference integration.

## D3D12 measurements, December 26 2026

Release, Windows ARM64, `GpuPathTracing`. Each pair is **p50 / p95 ms**, nearest rank, 12 warmup + 12 measured frames per case. At this short sample length p95 is the maximum, not a sustained tail estimate. GPU values are queue timestamps; they are not additive with synchronized wall time. No missing geometry or dropped draws were reported; animated cases recorded 12/12 GPU refits. No native Vulkan measurement.

| Mode | Motion | Wall | GPU frame | GPU DynamicLightingPass | GPU HybridReflectionTracePass |
|---|---|---:|---:|---:|---:|
| Original native | camera | 238.20 / 264.97 | 242.14 / 264.07 | 192.86 / 208.60 | 29.82 / 37.27 |
| Original native | character | 249.02 / 271.33 | 249.45 / 257.67 | 189.88 / 194.40 | 29.52 / 36.84 |
| Original native | dense | 519.69 / 556.02 | 526.43 / 555.16 | 438.03 / 463.79 | 50.11 / 65.31 |
| Performance | camera | 9.78 / 18.12 | 9.19 / 10.59 | 0.19 / 0.21 | 0.21 / 0.23 |
| Performance | character | 14.61 / 20.67 | 15.38 / 19.85 | 0.42 / 0.43 | 0.21 / 0.21 |
| Performance | dense | 15.82 / 20.62 | 15.30 / 20.36 | 0.50 / 0.54 | 0.19 / 0.21 |
| Quality | camera | 18.15 / 19.92 | 17.41 / 18.75 | 0.38 / 0.47 | 8.74 / 9.55 |
| Quality | character | 23.83 / 29.36 | 25.31 / 28.25 | 0.53 / 0.55 | 8.36 / 9.27 |
| Quality | dense | 29.54 / 30.95 | 28.90 / 34.42 | 0.65 / 0.90 | 11.41 / 11.79 |
| Native | camera | 22.34 / 24.10 | 20.68 / 21.93 | 0.99 / 1.02 | 1.12 / 1.12 |
| Native | character | 22.99 / 29.83 | 23.96 / 28.81 | 1.12 / 1.14 | 1.13 / 1.14 |
| Native | dense | 27.21 / 30.02 | 26.58 / 28.78 | 1.40 / 1.44 | 1.01 / 1.01 |
| Cinematic | camera | 78.03 / 81.89 | 78.59 / 81.14 | 29.75 / 30.41 | 29.28 / 31.52 |
| Cinematic | character | 83.81 / 88.31 | 83.44 / 86.95 | 29.30 / 30.65 | 28.38 / 34.40 |
| Cinematic | dense | 115.76 / 121.61 | 117.23 / 122.57 | 45.93 / 46.67 | 41.51 / 44.48 |

Performance missed 16.67 ms wall p95 in all cases despite meeting it at p50. Quality met 33.33 ms wall p95 (dense GPU p95 exceeded it); Native also met the 33.33 ms stretch goal. Cinematic missed 100 ms in the dense garden at both percentiles.

**Image and motion check.** Compared 1920×1080 RGB captures with the original `--1080p` path at identical simulation steps. Each cell shows mean absolute channel error on the last measured frame / mean absolute error of the signed next-frame change, in 8-bit code values. This is a short motion check, not a guarantee of stability.

| Mode | Camera | Character | Dense |
|---|---:|---:|---:|
| Performance | 10.22 / 4.83 | 9.74 / 1.24 | 11.59 / 7.72 |
| Quality | 9.93 / 5.07 | 9.44 / 1.18 | 11.38 / 7.47 |
| Native | 10.53 / 5.51 | 9.87 / 0.80 | 11.85 / 8.00 |
| Cinematic | 10.05 / 5.05 | 9.66 / 1.94 | 11.40 / 6.86 |

The firefly, garden and animated wings remain visible, but visual parity is **not** established. Hybrid captures are brighter by 6.5–9.2 mean RGB levels and show visible speckling on the glossy floor and pillars. Cinematic's character-only frame changes averaged 1.93 levels versus 0.78 in the original; reducing indirect-light noise without blurring moving edges remains necessary.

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
