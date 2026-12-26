# Drawing material domains

Use `Aibou.Rendering.Domains.MaterialDomainDraws` with the standard 3D renderer.
Set `RendererOptions.EnableDepthPrePass = true` before startup for decals and
volumes; both use the linear depth of opaque and cutout receivers. Reuse the
draw helper: its proxy mesh belongs to the host's content manager.

```csharp
// After host.Start(). ink implements Aibou.Rendering.Authoring.IMaterialSurface.
var draws = new MaterialDomainDraws(renderer, content);
var graph = MaterialDomainDraws.CreateGraph("Paint/Mark", MaterialDomain.Decal);
var asset = ShaderGraphAsset.Create("game:mark", graph);
renderer.Materials!.RegisterGraph(asset, ShadingModelId.Unlit);
var paint = Material.Create("Green paint", ink).Build(content, 64, 64,
    shaderTemplate: asset.AssetId);
uint id = draws.AddDecal(paint, Matrix4x4.CreateScale(2, 1, 0.2f)
    * Matrix4x4.CreateTranslation(0, 1, 0));
// Later: renderer.Scene.UpdateTransform(id, nextBox) or renderer.Scene.RemoveInstance(id).
```

`CreateGraph` decodes authored `BaseColor` and `Emissive` maps at `Uv0`, multiplies
by material factors and uses the product of texture and tint alpha. For custom
graphs, construct `ShaderGraphBuilder(name, domain)` and finish with `Surface`
instead of `OutputColor`. The GPU evaluates the graph at each fragment and
composites `albedo + emissive` without lighting. Serialize the graph with
`ShaderGraphAssetCodec` for cooking. Changing the domain requires a new template.

Each method also accepts an existing `Surface` material handle, including one
returned by `Material<T>.Build` without `shaderTemplate`. This keeps the source
graph, texture decoding and parameters, but overrides the draw geometry and
blending for that instance only. An explicit domain graph must match the method.

| Method | Geometry and compositing |
| --- | --- |
| `AddDecal(material, boxToWorld)` | Projects local XY along Z onto the closest opaque receiver inside the centered unit cube. Empty background is discarded. Drawn before other transparency. |
| `AddVolume(material, boxToWorld)` | Intersects the view ray with the centered unit cube and stops at opaque depth. The graph at the segment midpoint defines a homogeneous color and extinction `alpha` per world unit. Integrated opacity is `1 − exp(−max(alpha, 0) × length)`. |
| `AddParticle(material, center, size)` | Per-view camera-facing billboard with full world width and height, sorted back-to-front and depth tested without depth writes. |
| `AddCanvas(material, topLeft, size)` | UI rectangle in render pixels relative to the active viewport, positive Y down. Drawn above world transparency, independent of camera pose and world-origin shifts. |

Box transforms use scale, rotation and translation, not shear. Local UV `(0,0)`
is the upper left. All four use `TransparentForwardPass` and therefore composite
in HDR before post-processing, not after display encoding. Opaque defaults become
straight-alpha blending; explicit additive blending is preserved. The helper
returns scene IDs; apply view masks with `RenderScene.SetViewMask`.

`MaterialDomainRenderTests` exercises serialized graphs, typed texture authoring,
GPU pixels, clipping, thickness, camera changes and overlay blending on D3D12.
