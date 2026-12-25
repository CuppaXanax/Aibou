# R12: High-fidelity animated portrait acceptance

This acceptance composes existing native Prism fixtures into a portrait
relight sequence: a calibrated portrait camera, physical lighting, a
scene-linear HDR environment, a shadow-casting local light and animated
geometry. The separate TAA case compares the temporal result to a
zero-history current-frame control. It complements, rather than replaces,
the [R1 radiometric calibration](r1.md#native-calibration-record),
[R2 local shadow probes](r2.md#acceptance) and
[R7 temporal reconstruction evidence](r7.md#acceptance).

## Tests and fixed metrics

`PrismFidelityCertificationTests` runs on native D3D12 and Vulkan when the
device and shader-toolchain probes pass. A missing backend is reported as a
skip; it is not evidence for that backend.

| Test | Acceptance metric |
|---|---|
| `PhysicalPortraitCalibration_100LuxGrayCardMatchesSceneLinearRadiance` | The 18% card under a 100-lux physical directional light measures `18 / pi = 5.7296 cd/m²` at the portrait center, within 12% relative error. |
| `AnimatedPortrait_PhysicalKeyHdrEnvironmentAndPointShadowsRelightInLinearHdr` | At least 24 pixels change by 0.05 or more per RGB channel when the physical key is added and when the portrait moves. Toggling the point-light shadow changes at least four pixels. A quarter-turn of the HDR environment produces mean absolute RGB difference (MAD) of at least 0.005, while the scene-linear peak remains above 1. |
| `AnimatedPortrait_TaaTracksPoseWithinCurrentFrameResidualBound` | The pose change has mean absolute RGB difference above `0.0001`; the temporal-vs-current-frame residual divided by current-frame change is at most 45%. The test requires `TaaPass`. |

The captures are scene-linear HALF RGBA. The metrics deliberately test
radiometric behavior and visible changes, not a graded display image. The
physical key is 100 cd with a 2 cm source radius; the 16x8 HDR environment
uses a synthetic bright-texel pattern, not a production HDRI. The shadow
acceptance is a feature-toggle pixel-change check, not a measured penumbra
or a full shadow-quality score. The face and eyes are redistributable
procedural spheres; they do not model skin, hair, facial rigging or
production animation.

The TAA comparison uses a paired scene with history enabled versus disabled.
It checks pose-motion residual only; it does not certify every material,
disocclusion, camera-cut or transient case. The broader
`TemporalReconstructionGpuTests.TaaReconstructsAnimatedEdgesTransientGeometryHighlightsAndCameraCuts`
records those separate cases and their residual ratios. These are correctness
probes, not timing or scalability measurements. Ray-traced/reference
transport, path-traced convergence, offline final quality, WebGPU/browser
support and hardware-specific performance are not claimed here.

## Related evidence

The native outdoor scene remains a separate, useful R12 exterior proof:
[`AtmosphereGpuTests.OutdoorTraversal`](../../tests/Aibou.IntegrationTests/AtmosphereGpuTests.Outdoors.cs)
streams terrain, foliage, decals, water and particles through five large
origin shifts on D3D12 and Vulkan, with dynamic-lighting history enabled.
The [R9 record](r9.md#acceptance) reports worst normalized shift deltas of
0.0089% (D3D12) and 0.0114% (Vulkan), plus underwater center-ray
transmission 0.36783 against the Beer-Lambert expectation 0.36788. That
proves outdoor continuity and absorption in its fixture; it does not claim
portrait relighting or calibrated outdoor sunlight.

The [R1 native calibration record](r1.md#native-calibration-record) supplies
the independently measured Lambertian and inverse-square controls, HDR
environment rotation, and physical imaging results that this portrait
sequence reuses. Its reported one-card, 100-lux rough-PBR measurement is
not the diffuse-only oracle used in the new calibration test.

Run the focused native cases with:

```powershell
dotnet test tests\Aibou.IntegrationTests -c Release --filter "FullyQualifiedName~PrismFidelityCertificationTests"
```

## Windows measurement

Release, `bec4fcc` plus the [R12 changes](r12.md), .NET 11.0.1,
Windows ARM64. Both D3D12 and Vulkan
reported the following values to the precision shown:

| Probe | Result |
|---|---:|
| Card / expected | 5.8164 / 5.7296 cd/m² (1.52% error) |
| Key / shadow / pose changed pixels | 13,049 / 291 / 7,185 |
| Rotated HDR environment MAD / peak | 1.3091 / 25.438 |
| TAA residual / motion change | 1.6% |

The outdoor traversal reproduced the R9 shift and transmission values.
These are separate fixtures, not a continuous interior-to-exterior shot.
