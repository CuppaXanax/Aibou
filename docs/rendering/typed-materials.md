# Typed materials

Use `Aibou.Rendering.Authoring` with the `Aibou.Shaders.Generator` analyzer.
There are two consumption paths. **Build** evaluates UV functions once when
creating a material. **Upload** supplies a live bindless shader with typed
data. Upload does not translate arbitrary .NET methods into shader code.

```csharp
using System.Numerics;
using Aibou.Rendering.Authoring;

[AibouMaterial]
public partial struct WeatheredMetal
{
    public Texture2D Albedo;
    public Texture2D RustMask;
    public Texture2D DetailNormal;
    public float Weathering;

    public readonly Surface Evaluate(SurfaceInput input)
    {
        Vector4 n = DetailNormal.Sample(input.UV);
        var normal = new Vector3(n.X, n.Y, n.Z) * 2 - Vector3.One;
        var steel = new Surface(Albedo.Sample(input.UV), 0.9f, 0.3f, normal);
        var rust = new Surface(new Vector4(0.6f, 0.15f, 0.02f, 1), 0, 0.85f, normal);
        return Surface.Blend(steel, rust, RustMask.Sample(input.UV).X * Weathering);
    }
}
```

Construct `Texture2D` from an `IContentManager` and resident texture handle.
The CPU sampler expects RGBA8 data, decodes sRGB, and defaults to bilinear
repeat. Use `MaterialSampler(Clamp: true, Point: true)` for nearest clamp.
`MaterialBuffer<T>` copies unmanaged elements and exposes a read-only span.

```csharp
var armor = Material.Create("Armor", parameters)
    .Layer(static (p, i, s) => s with { Roughness = s.Roughness * 0.8f })
    .Layer(Snow, mask: SnowCoverage);
var damaged = armor.Derive("Damage", p => p with
{
    RustMask = new(content, damageMask), Weathering = 1
});
scene.SetMaterial(left, armor.Build(content, 512, 512));
scene.SetMaterial(right, damaged.Build(content, 512, 512));
```

`Snow` and `SnowCoverage` take `(WeatheredMetal, SurfaceInput)` and return
`Surface` and `float` respectively. Inherited functions receive the child's
parameters. Blends clamp the mask and normalize tangent normals. Prefer
static functions: values captured in closures are not snapshotted.

`Build` produces ordinary registered base/alpha, metallic-roughness, optional
tangent normal and HDR-scaled emissive maps. Raster, coverage, ray hits,
CPU and GPU transport consume the same assets through their standard paths.
Color uses the renderer's authored RGB transfer; other channels are linear.
This is a resolution-dependent, 8-bit-per-channel UV bake, not a per-pixel
world-space evaluation. Cache and reuse the resulting handles. Rebuild after
changing inputs, not every frame. For transparent or cutout surfaces pass
`blend` or `alphaCutoff`. See [domain draws](material-domains.md) for
decals, volumes, particles and canvas.

## Direct GPU access

`MaterialWriter.Upload(device, parameters)` owns a structured float4 buffer
and the texture and buffer descriptors it references. Pass `Index` to a
bindless `[AibouShader]` or call `Bind(scene, instanceId)` to put the index
and row count in `custom3.xy` on that instance. A shader must explicitly
read this row; the default surface does not interpret it. Clear the override
or replace it and wait for submitted draws before disposing the old block.

Public instance fields get `<Name>Offset` byte constants and the type gets
`GpuSizeInBytes`. Scalars (`float`, `int`, `uint`, `bool`) and numerics
vectors occupy one zero-padded row; `Matrix4x4` occupies four row-major rows.
Resource rows contain uint bits: texture index/width/height, sampler
clamp/point flags, or buffer descriptor/count/byte stride. Offsets follow
file path then declaration order. Changing the layout requires rebuilding
consumers. Pass offsets as shader constants when both generators run in the
same compilation.

`MaterialResources.ReadRow`, `ReadBufferRow` and `SampleTexture` use
bindless resources. Reinterpret integer lanes with `ShaderMath.AsUInt`.
Buffer payloads are tightly packed and padded at the end to 16 bytes;
`ReadBufferRow` addresses rows, not elements. The texture upload supplies
the base mip. This path requires bindless support, not WGSL. Device memory
and descriptor limits still apply. See `WeatheredMetal`, `MaterialBlockShader`
and `DynamicLightingMaterialGpuTests` in the integration suite.
