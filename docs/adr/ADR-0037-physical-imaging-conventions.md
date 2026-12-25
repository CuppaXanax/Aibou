# ADR-0037: Physical imaging conventions for R1

## Status

Accepted design for [ADR-0036](ADR-0036-unified-high-fidelity-and-cinematic-rendering.md).
Implementation and evidence are tracked in the [R1 dispatch](../rendering/r1.md).
These are opt-in contracts, not claims about the current renderer.

## Decision

Use the same definitions of brightness, lens framing and linear image data
for interactive views, movie samples and the future reference integrator.
Keep physical inputs distinct from existing artistic multipliers.

### Quantities and lighting

- In the physical profile, one world unit is one metre. Use seconds, radians
  and dimensionless ratios unless an API explicitly names another unit.
  Lens and sensor dimensions are in millimetres. Reject non-finite inputs
  and invalid domains before recording GPU work.
- Directional input is illuminance in lux on a perpendicular receiver.
  Point and spot input is luminous intensity in candela. For an isotropic
  source, `I = lumens / (4 pi)`. For a spot, integrate its actual angular
  falloff before converting flux; do not use the isotropic factor.
  Use inverse-square falloff outside a documented finite source radius.
  Keep range attenuation separate from the photometric conversion.
- Linear RGB in the physical profile uses sRGB/Rec.709 primaries and D65.
  Luminance `Y = dot(rgb, (0.2126, 0.7152, 0.0722))` is in cd/m² for
  calibrated radiance data. Normalize light chromaticity to unit Y before
  scaling by intensity. Kelvin changes chromaticity, not the stated lux.
  A diffuse reflector of albedo `a` under irradiance `E` returns `a E / pi`
  in the corresponding photometric convention. This is not spectral transport.
- Imported latitude-longitude environments carry orientation, color space
  and scale. A file being HDR does not imply absolute calibration. Require
  a declared conversion for absolute use; retain a relative mode. Use +Y up,
  centre -Z, increasing U toward +X and north at V=0. Weight samples by
  texel solid angle, normalize the distribution, and use a uniform-sphere
  distribution for a black map. Sky, diffuse, specular and ray sampling
  must rotate together. Do not silently add a second sun.

### Camera and time

- Preserve right-handed row-vector matrices and [0,1] depth. A perspective
  lens uses `verticalFov = 2 atan(effectiveGateHeight / (2 focalLength))`.
  Name the sensor-fit policy explicitly; default to fitting the vertical
  gate, including portrait output. Lens shift is a fraction of the fitted
  gate. Orthographic height is the full visible height in world units.
  Projection jitter is in render pixels, separate from lens shift.
- Projection, inverse projection, culling, shadow fitting, clustered light
  selection, depth reconstruction, picking and ray generation must agree.
  Reset per-view history on cuts and incompatible changes. Reject unsupported
  combinations rather than feeding orthographic depth through perspective math.
- Use [ADR-0018](ADR-0018-virtual-production.md) rational frame time.
  A shutter duration of `t` seconds occupies `t * fps` frames. Exposure uses
  seconds, not a simulation delta. Movie scheduling owns subframe time; a
  renderer sample must not advance gameplay or sample the shutter twice.

### Exposure and output

1. Capture scene-linear radiance before exposure, tone mapping, display
   encoding and UI. Undo internal pre-exposure if used. Preserve values above
   one. Define alpha and range at every readback or accumulation boundary.
2. Choose one exposure source per view: legacy multiplier, physical manual
   or metered. `EV100 = log2(N² / t * 100 / ISO)` for f-number `N`.
   Use `gain = 2^(compensationEV - EV100) / 1.2` as the initial saturation
   convention. Positive compensation brightens. Do not multiply by legacy
   exposure as well. Record the convention in shot metadata.
3. Meter unexposed luminance. Define histogram range, percentile clipping,
   black-frame behavior, adaptation rates and limits. Isolate history by
   view. Reset on cuts. Fix or deterministically replay exposure for
   subframes, tiled output and resume; never advance adaptation per sample.
4. Apply white balance, grading and the selected display transform once
   for viewing. Preserve the existing `Exposure = 1.15`, ACES and sRGB
   defaults for legacy scenes. A tone curve is not a complete color-management
   system. Do not claim OCIO or HDR display output on this basis.
5. Reuse [MovieExporter](../movie-export.md). Its evaluator receives linear
   straight-alpha RGBA; filtering uses premultiplied linear light. Send
   ungraded beauty to HALF EXR. For display PNG, transform after sample
   accumulation and before the writer's single sRGB encoding. Extend the
   output boundary if needed; do not decode an 8-bit screenshot into EXR.

## Consequences

Existing scenes, materials, packaged content and simple FOV cameras retain
their behavior unless explicitly migrated. In particular, do not reinterpret
the current procedural sky's artistic sun scale as lux. Profiles must expose
their units and reject conflicting inputs. New codecs and optional native
tools stay out of the mandatory player dependency set. Verify the numerical
invariants and the final images independently: a pleasing tone map can hide
a broken light scale.
