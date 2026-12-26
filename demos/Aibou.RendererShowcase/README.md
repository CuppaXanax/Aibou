# Gilt / Lantern Court

Run from the repository root on Windows with D3D12:

```powershell
dotnet run -c Release --project demos\Aibou.RendererShowcase
dotnet run -c Release --no-build --project demos\Aibou.RendererShowcase -- --benchmark --frames 60 --capture
dotnet run -c Release --no-build --project demos\Aibou.RendererShowcase -- --benchmark --1080p --frames 30
```

Fly the clockwork firefly with **WASD**, hold **Space** to rise, use **Left/Right** to orbit and **Up/Down** to zoom. **G** switches between raster lighting and dynamic transport. **Escape** quits. The window reconstructs 960×540 from jittered 640×360 samples using HDR temporal anti-aliasing. `--1080p` requests native 1920×1080 with TAA. The showcase opts into FXAA after tone mapping to smooth remaining bright edges without filtering the history. `--frames N` also limits windowed runs for smoke tests.

Lighting reprojects the previous pose per hit, shortening history for moving surfaces rather than the entire scene. Three edge-aware à-trous passes at 1, 2 and 4 pixel spacing use local luminance variance to limit wider filtering. The filtered result goes to presentation, not back into the lighting history.

The three-bone character shares its pose between rasterization and dynamic lighting. The court combines toon enamel, textured PBR tiles, hybrid reflections, sun shadows, atmospheric fog, water over planted terrain, and a seeded `Aibou.Vfx` particle emitter driving emissive mesh instances. The lamp follows the character.

`--benchmark` runs offscreen at 480×270 with VSync off. Each case warms up for 12 frames before collecting 60 frames by default. The camera first orbits a frozen pose; then the character, motes and light animate with the camera fixed; finally both move among 480 additional garden instances. Simulation steps at 1/60 s. Nearest-rank p50/p95 measure wall time including scene updates, host tick and a GPU idle wait each frame, not GPU-only time or pipelined throughput. Check the printed device, pass list and GI path for hardware fallbacks.

`--capture` writes one PNG per case outside timing to `artifacts\RendererShowcase`. Used alone, it saves the same temporally reconstructed 960×540 output as the window.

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
