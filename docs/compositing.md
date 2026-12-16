# Aibou.Compositing

`Aibou.Compositing` provides isolated 2D layer compositing without a dependency
on `Aibou.Rendering` or `Aibou.World`. Author source pixels in linear-light,
premultiplied RGBA. `LinearCompositor.Compose` applies source-over in authored
order, optional linear masks and straight-RGB color keys, and an affine transform
per layer. The span overload writes into caller-owned storage and performs no
managed allocations after warmup. The allocating overload is intended for
offline exports.

`CompositingPassGraph` captures named outputs and exports each pass independently.
It is a composition-level pass recipe, not a render graph: hosts may wire its
named exports into existing rendering recipes when desired.

`GpuCompositor.Compose` consumes the same CPU-authored layer descriptors,
prepares masks/keys, uploads temporary linear RGBA8 sources and composites
transforms and alpha on an existing `GpuDrawingDevice` into an existing
`GpuDrawingTarget`. GPU output is linear premultiplied RGBA8; HDR values are
clamped to the target range. Temporary textures are disposed after command
submission, relying on the RHI device's deferred native destruction. Callers
that retain other resources referenced by GPU work can queue them in
`FenceRetirementQueue`, pass completed fence values to `Collect`, and provide a
wait callback that guarantees completion on final disposal. Do not rely on
`IRhiDevice.WaitIdle` on a backend that documents it as a no-op.
GPU uploads currently perform filter preparation on the CPU; the GPU performs
the transformed ordered blend. Unsupported source formats/readback and external
video decoder interop are not synthesized.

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
`LinearCompositor`, and `CompositingPassGraph`. GPU hosts use
`GpuCompositor` with the existing drawing device/target, and fence-owning hosts
use `FenceRetirementQueue`.
