# Toon render profiles

Each material slot of a scene instance can be switched at runtime between six shading profiles. Nothing is
reloaded. Defaults do not change: an authored `Aibou/MToon` material without the new parameters renders exactly
as before (`toonLighting` = 0, Lit).

| Profile | Template | Lighting |
| --- | --- | --- |
| `MToonUnlit` | `Aibou/MToon` | Ignores scene lights, shadows and environment. Base color is banded toward the shade color by a view-keyed toon step, then scaled by `toonUnlitExposure`; emissive is added. `toonUnlitShade` = 0 gives flat color. |
| `MToonLit` | `Aibou/MToon` | The existing integrated toon model: ramps, rim, matcap, specular, ink outline, cascaded shadows, hair shadow. |
| `ToonSubsurface` | `Aibou/MToon` | MToon Lit plus a wrapped scatter band at the terminator and a back-lit transmission lobe. |
| `ToonSubsurfaceProfile` | `Aibou/MToon` | MToon Lit plus a per-channel, curvature-driven diffusion profile and Beer-Lambert transmission. |
| `Pbr` | `Aibou/Standard` | The existing physically based metallic-roughness shading. |
| `Custom` | Any registered template | A user template; see [Custom templates](#custom-templates). |

The four MToon profiles select a 2-bit draw flag (`MaterialDrawFlags.ToonLightingMask`, bits 12-13). They share
one shader permutation, so they do not add pipelines or cooked variants. `Pbr` and `Custom` change the template,
so they need that template's permutation. For packaged games, see [Packaging](#packaging).

## Switching at runtime

```csharp
using Aibou.Rendering.Materials;

var renderer = host.Services.GetRequiredService<RendererSubsystem>();
using var overrides = new MaterialProfileOverrides(renderer.Scene, renderer.Materials!, content);

overrides.Apply(faceInstance, MaterialRenderProfile.ToonSubsurfaceProfile,
    ToonSubsurfaceSettings.FromProfile(ToonDiffusionProfile.Skin));
overrides.Apply(clothInstance, MaterialRenderProfile.MToonUnlit);
overrides.Apply(metalInstance, MaterialRenderProfile.Pbr);
overrides.Apply(propInstance, MaterialRenderProfile.Custom, customTemplate: "Studio/Hologram");

overrides.Clear(faceInstance);   // the instance points at its exact source material handle again
overrides.ClearAll();
```

- **Per instance, not per handle.** Several avatars or primitives often share one material handle. `Apply`
  registers a derived copy for that instance only. The shared source material and its `MaterialInstance` are
  never mutated.
- **Preserved authoring.** The derived copy keeps the source's textures, scalars, vectors, blend mode, alpha
  cutoff, cull mode, double-sidedness and feature overrides. Only the template, shading model and toon lighting
  mode change.
- **Cheap switching.** Switching between the four MToon profiles reuses the same derived copy and only changes
  `MaterialInstance.ToonLighting` (and `Subsurface` when settings are passed). Switching to or from `Pbr` or
  `Custom` creates a new copy and releases the previous one. `Clear` and `Dispose` restore the source handle,
  release the derived residency reference and remove its cached `MaterialInstance`.
- **Live tuning.** `TryGetMaterialInstance` returns the derived instance. Its `Subsurface`, `ToonUnlitExposure`
  and `ToonUnlitShade` can be edited every frame.

Limitations:

- An active override does not pick up hot reloads of the source material. Call `Apply` again.
- Going MToon -> `Pbr` -> MToon starts from the source material's settings again.
- Released derived copies are unpinned standalone materials. `ContentManager.EvictUnused` reclaims them.

## Per-material parameters

These parameters can also be authored in an `.aiboumat` (template `Aibou/MToon`; the validator rejects
`toonLighting` on other templates):

| Name | Type | Meaning |
| --- | --- | --- |
| `toonLighting` | int 0..3 | 0 Lit, 1 Unlit, 2 Subsurface, 3 SubsurfaceProfile |
| `toonUnlitExposure`, `toonUnlitShade` | scalar | Unlit exposure; amount of shade banding (0..1) |
| `subsurfaceProfile` | int 0..3 | Preset: 0 skin, 1 wax, 2 jade, 3 fur. Explicit values below override it. |
| `subsurfaceColor` | vector RGB | Scatter tint multiplied with the lit albedo |
| `subsurfaceStrength` | scalar 0..4 | Terminator scatter amount |
| `subsurfaceThickness` | scalar 0..1 | Thicker transmits less |
| `subsurfaceWrap` | scalar 0..1 | Terminator wrap width (mode 2) |
| `subsurfaceTransmission`, `subsurfaceFocus`, `subsurfaceDistortion` | scalar | Back-light lobe strength, exponent and normal distortion |
| `subsurfaceDepth` | scalar, metres | How far toward the light the transmitted light enters and its shadow is sampled |
| `subsurfaceRadius` | vector | RGB diffusion radii in millimetres, W falloff exponent (mode 3) |

None of these parameters uses a custom-scalar slot.

## Technique

Both subsurface modes are **analytic, per-pixel approximations evaluated inside the toon lighting loop**. They are
not screen-space diffusion: nothing blurs irradiance across neighbouring pixels, and there is no separable
diffusion pass, no extra render target and no temporal accumulation.

- **ToonSubsurface (mode 2).**
  - A wrapped, toon-stepped band (`ToonScatterBand`) widens light past the terminator by `subsurfaceWrap`. This
    softens the shadow edge while the authored ramp stays crisp elsewhere.
  - Transmission is a view-dependent lobe around the distorted light direction (focus, distortion). It is banded
    by the toon step, scaled by `1 - thickness`, and appears only on the side facing away from the light.
- **ToonSubsurfaceProfile (mode 3).**
  - Each RGB channel gets its own wrap width from the diffusion radius in millimetres, times surface curvature
    (`EstimateCurvature`, from screen-space derivatives of the normal and position). The falloff exponent shapes
    it. This is a pre-integrated-skin style approximation: long red radii carry warm light into the shadow, and
    short blue radii keep the edge crisp.
  - Transmission uses Beer-Lambert attenuation per channel over `thickness * subsurfaceDepth`.
- **Shadowing (both modes).** Scatter and transmission are multiplied by the cascaded shadow visibility. It is
  sampled at the light entry point (`worldPos + L * subsurfaceDepth`) and multiplied by the hair shadow. Light
  that is blocked before entering the surface therefore does not glow through.
- **Preserved toon features.** Shade ramps, rim, matcap, specular, emissive and ink outlines are unchanged. The
  subsurface term is added to the direct light only.

Known limits:

- Mode 3 adds nothing on flat surfaces (curvature 0). Use mode 2 for planes and cards.
- Derivative-based curvature shimmers slightly on dense, noisy normals and at silhouettes.
- There is no true thickness map. `subsurfaceThickness` is a per-material constant.
- Only the directional (sun) light scatters and transmits. Point and spot lights keep the regular toon response.
- Translucency is not real: there is no light transport through geometry, so thin ears or fingers glow only as
  much as the lobe and thickness allow.

## Custom templates

Register the template before calling `Apply`:

```csharp
ShaderAsset shader = shaderLibrary.FindByName("Studio/Hologram")!; // registered with the ShaderLibrary first
renderer.Materials!.RegisterTemplate(new MaterialTemplate("Studio/Hologram", shader, ShadingModelId.Unlit));
```

`Apply(..., MaterialRenderProfile.Custom, customTemplate: "Studio/Hologram")` checks
`MaterialRegistry.CanResolveTemplate` first. If the name is not registered, it throws `InvalidOperationException`
and leaves the instance untouched. The material registry would otherwise silently fall back to `Aibou/Standard`.
A missing or blank name throws `ArgumentException`.

## Packaging

The MToon profiles need no extra cooked shaders: they are draw flags on the already-cooked `Aibou/MToon`
permutation.

`Pbr` and `Custom` overrides need their template permutation in `Shaders/shaders.bin`. Otherwise a strict
packaged run fails with `Shader coverage failed`. To include them, use either option:

- Add a companion `.aiboumat` in the content tree. Give it the target template and the **same blend mode, alpha
  cutoff, cull mode and features** as the source, for example `Avatar/Face.pbr.aiboumat`. Every cook discovers
  `.aiboumat` files.
- List the permutation under `extraPipelineVariants` / `extraShaderVariants` in `Content\Shaders.aiboushaders`.
  See [jam.md](jam.md#shader-coverage). For a custom template that has no `.aiboumat`, use
  `extraGeneratedShaderEntries` or `extraRequests` with a `logicalPath`.

Games that never switch profiles cook exactly the same archive as before.

## Production sample lookdev

`samples\Aibou.Samples.Production` has a `lookdev` mode. It renders stills with three lights:

- `key`: front three-quarter;
- `side`: grazing, which shows the terminator;
- `back`: behind the model, which shows transmission and rim.

It needs no blink morphs or head bone. It prints and writes (`slots.txt`, UTF-8) every material slot as its
authored index and exact name.

Targeting:

- `--targets` takes comma-separated **exact** selectors: a slot index, an exact (ordinal, case-sensitive) material
  name, or `*`.
- Each selector can carry `=Profile` to mix profiles. Otherwise `--profile` applies.
- A selector that matches nothing fails and lists the available slots. Nothing is matched by substring, so eyes,
  glass and hard-surface slots stay authored unless named.
- An exact selector wins over `*`.

Other options:

- `--diffusion skin|wax|jade|fur` passes preset settings to the subsurface profiles.
- `--ab 1` also writes the authored look and a side-by-side `*-ab.png`, and prints the mean RGB difference.
- `--framing full` fits the whole model bounds. `portrait` (the default) frames the head, or falls back to full
  when there is no head.

Seed-san portrait A/B from the repository root (face, skin and hair slots only; eyes, glass and metal stay
authored):

```powershell
$sample = 'samples\Aibou.Samples.Production'
dotnet run -c Release --project $sample -- assets\Seed-san.vrm artifacts\look-seed lookdev `
    --targets "11=ToonSubsurfaceProfile,2=ToonSubsurfaceProfile,8=ToonSubsurfaceProfile,0=ToonSubsurface,1=MToonLit" `
    --diffusion skin --ab 1
```

A generic user-provided PMX or VRM. Paths may contain any Unicode characters. Mix slots by index or exact name.
`--diffusion` applies to every subsurface slot in the run, so use one run per preset:

```powershell
dotnet run -c Release --no-build --project $sample -- "D:\lookdev\模型\avatar.pmx" artifacts\look-pmx lookdev `
    --targets "0=ToonSubsurfaceProfile,9=ToonSubsurface,15=ToonSubsurfaceProfile,8=MToonLit,16=Pbr" `
    --diffusion fur --framing full --ab 1
```

The same `--targets`/`--profile`/`--diffusion` options also apply to the movie presets (`preview`, `1080p`,
`portrait`, ...). The profile plan is hashed into the frame fingerprint, so profiled renders never resume
authored frames. Runs without targets keep the existing fingerprint.

### Production look

`--look production` is an opt-in lookdev presentation for commissioned-short stills. Without it (or with
`--look authored`), lookdev renders exactly as before. It applies to `lookdev` only.

| Area | `authored` (default) | `production` |
| --- | --- | --- |
| Anti-aliasing | none; `--scale` only enlarges the PNG | renders at `--scale` (default 3) and applies `--spatial` (default 4) Halton-jittered samples, averaged in linear light down to 540×960 |
| Display | ACES, exposure 1.15, vignette 0.35 | no tonemap curve, exposure 1, no vignette; cool shadow grade preserving black ink and highlights |
| Lights | sun 2.8/3.2 plus a cool point fill in `full` | one π-intensity sun per still and no fill, so cel bands come from one direction |
| Shadows | 256 map, 50 m | 2048 map fitted to 6 m |
| Outlines | authored width, may break up below 1 px | authored width with a pixel floor (`outlineMinPixelWidth`): 1.25 px, 0.6 px on face/skin, none on eyes/mouth |
| Materials | authored | MToon slots get threshold shadows, toon point lights, warm skin and cool cloth shade colours, and a faint rim |
| Framing | bind-pose bounds, 51° lens | posed silhouette (arms lowered), 3/4 hero angle, 30° lens |

Material groups come from name keywords (`目 眼 瞳 eye iris mouth 口 牙 舌` for eyes, `颜 顔 脸 face skin 肌` for
face). Everything else uses the default group. Art direction is reapplied after every profile override, so both A/B
panels share the same presentation and only the profile differs.

With `--ab 1`, production also writes:

- `*-ab.png`: authored, profiled and a difference heat map. Grey means unchanged; changed pixels go blue, then
  yellow, then red.
- `*-diff.png`: the heat map on its own.
- `stats.txt`: RMSE, SSIM, mean and max error and the changed-pixel fraction for each light.
- A per-slot isolation sweep under the key light. It shows how much each targeted slot changes on its own.

Every look prints a `WARNING` when less than 0.5% of pixels change, because such an A/B is effectively a no-op.

```powershell
dotnet run -c Release --project $sample -- "D:\lookdev\avatar.pmx" artifacts\look-prod lookdev `
    --targets "*=MToonLit" --look production --framing full --ab 1
```

`outlineMinPixelWidth` is an ordinary material scalar. A `.aiboumat` or a `MaterialInstance.OutlineMinPixelWidth`
edit can opt any material in, in games as well. It widens only hulls that would project narrower than the floor. It
never adds an outline to a material whose `outlineWidth` is 0.

The goal is a clean cel finish, not the authoring of missing maps. Models without ramp, ilm or SDF face maps still
shade with a single band. Add those maps to the model for stylised face shadows.

### Art direction

Example look goals are generic: cool blue-grey shadow bands on white fur or hair (`--diffusion fur` scatters
blue), dark charcoal cloth (`MToonLit`), warm gold metal accents (`Pbr`), and crisp silhouettes (the ink outline is
untouched by every profile). Do not source, copy or recreate assets or characters from existing games.
Use your own models.
