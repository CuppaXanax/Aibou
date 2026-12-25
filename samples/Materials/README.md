# Reusable material surfaces

These source samples use the Standard surface family and the generated shader
library contract. Consumers register the generated surface/module pair with
`renderer.Materials.RegisterSurface(...)`, then put the resulting surface IDs
on ordinary `AibouMaterial` assets. Import `Clay/ClayMaterial.props` and
`Enamel/Enamel.props` to compile the corresponding sample shader sources.

## Clay

`ClayMaterialShader` samples `custom0` as a triplanar detail tile in rest-object
space. Its projections are weighted by the rest normal. The material vector
and texture slots use separate value stores, so a clay material can set both:

- `custom0` vector: instance tint in RGB; W blends the tint in.
- `custom0` texture: shared detail tile; its RGB modulates pigment.
- `custom1` scalar: detail strength.
- `custom2` scalar: triplanar tiling scale.

The custom texture is a material-level resource, while custom scalar and vector
rows can be overridden per render instance. The shader's `EvaluateLight` supplies a
stylized per-light response; light radiance, attenuation, visibility, indirect
lighting, emissive contribution and fog remain renderer-owned.

## Cel enamel

`EnamelMaterialShader` independently authors a cel-banded diffuse and glossy
response. Its `custom0` vector RGB is a tint and W is its blend amount. Like
Clay, it leaves per-light radiance, attenuation and visibility to the
renderer.

Both evaluators affect the Standard direct-light path only. They do not replace
the Standard surface family or add material-specific light loops/programs.
`MaterialSurfaceM3E2ETests` is the WARP GPU acceptance fixture for texture
sampling, shared-template instance overrides, directional/local relighting,
occlusion and indirect-only lighting.
