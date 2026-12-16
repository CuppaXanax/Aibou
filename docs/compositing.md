# Aibou.Compositing

`Aibou.Compositing` provides isolated 2D layer compositing without a dependency
on `Aibou.Rendering` or `Aibou.World`. Author source pixels in linear-light,
premultiplied RGBA. `LinearCompositor.Compose` applies source-over, additive,
multiply, screen, or holdout blending in authored order, optional linear masks
and straight-RGB color keys, and an affine transform per layer. The span overload
writes into caller-owned storage and performs no managed allocations after
warmup; it rejects source/output aliasing before clearing the output.

`CompositingPassGraph` captures named outputs and exports each pass independently.
It is a composition-level pass recipe, not a render graph: hosts may wire its
named exports into existing rendering recipes when desired.

Use `GpuCompositor.PrepareLayer` once per source revision to filter and upload a
reusable `PreparedGpuLayer`. Repeated `GpuCompositor.Compose` calls with prepared
layers reuse those GPU images without per-call source allocation or upload.
Dispose prepared layers after their last use; `GpuDrawingImage` destruction goes
through the owning RHI, whose deferred releases protect submitted work through
its fence. The raw `CompositingLayer` overload is a one-shot convenience path
that prepares and retires temporary images on each call.

GPU output is linear premultiplied RGBA8; HDR values are clamped. Filter
preparation remains CPU-side; transforms and supported blends run through the
existing GPU drawing device. Only source-over and additive are supported on GPU.
Multiply, screen, and holdout are implemented by the CPU compositor and
explicitly rejected by GPU composition before the target is cleared; the drawing
API's multiply operation is not equivalent to the compositor's premultiplied
multiply. Unsupported source formats/readback and external video decoder
interop are not synthesized.

## Example

From the repository root:

```powershell
dotnet run --project samples\compositing\Aibou.Compositing.Sample.csproj
```

Expected output:

```text
Beauty linear PM RGBA: 0.50, 0.00, 0.50, 1.00
```

The public CPU integration contract is `CompositingLayer`, `LinearRgba`,
`LinearCompositor`, and `CompositingPassGraph`. GPU hosts prepare reusable
`PreparedGpuLayer` instances and pass them to `GpuCompositor.Compose` with the
existing drawing device/target or GPU surface.
