# VFX memory placement and budgets

`IRhiDevice.Capabilities.MemoryTopology` reports backend-observed host/device memory access:

- D3D12 queries `D3D12_FEATURE_ARCHITECTURE1` and falls back to `ARCHITECTURE`; failed queries report `Unknown`.
- Vulkan reports `Unified` when every device-local heap has a host-visible memory type and there is no separate host-visible system heap. A discrete GPU with a host-visible BAR and a separate system heap stays `Discrete`. No device-local heap means `Unknown`. This describes the exposed memory access topology, not the adapter name.
- `Unknown` retains the safe `Default`-heap fallback.

`VfxMemoryEstimate.SelectBufferHeapType` opts read-only buffers into `Upload` on a `Unified` device. Copy destinations, unordered access and acceleration-structure storage remain on `Default`; the persistent particle pool is GPU writable and therefore always uses `Default`, regardless of topology.

For a VFX pool, `VfxMemoryEstimate.ForParticles(count)` estimates `64 * count` resident bytes and one full-record read plus write (`128 * count` bytes) per compute dispatch. The bandwidth figure is a conservative admission estimate, not a hardware-counter measurement.

Pass a `VfxMemoryBudget` to `GpuParticlePool` to enforce a resident-byte cap and a per-frame dispatch-bandwidth cap:

```csharp
VfxMemoryEstimate estimate = VfxMemoryEstimate.ForParticles(particleCount);
var budget = new VfxMemoryBudget(maxResidentBytes, maxBandwidthBytesPerFrame);
using var particles = new GpuParticlePool(device, initialParticles, budget);
```

Construction reserves estimated memory before creating the GPU buffer and releases it on failure or disposal. Each `Dispatch` records its estimate against `device.CurrentFrameIndex` before command recording; dispatches beyond the configured limit fail immediately. Advancing the RHI frame index resets the CPU-only counter. This does not wait for GPU work or introduce per-frame GPU synchronization. Other VFX resources (including grids) can use the same `Reserve(estimate)` / `RecordDispatch(estimate, frameIndex)` API and dispose their reservation with their resource lifetime.

`new GpuVfxGrid(device, width, height, depth, initial, budget, readsPerCell: 8)`
reserves both float4 buffers (`32 * width * height * depth` bytes). `BeginWrite`
charges one output and the configured number of reads per cell for each pass,
including each substep. Use the largest stencil in a mixed stack for a conservative
estimate. A denied pass leaves the previous results intact; earlier passes are not
rolled back. `VfxMemoryEstimate.ForGrid` exposes the same calculation for planning.

Budgets are opt-in. Existing constructors and backend allocator behavior remain unchanged.
