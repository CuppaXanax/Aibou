# VFX memory placement and budgets

`IRhiDevice.Capabilities.MemoryTopology` reports backend-observed host/device memory access:

- D3D12 queries `D3D12_FEATURE_ARCHITECTURE1` and falls back to `ARCHITECTURE`; failed queries report `Unknown`.
- Vulkan inspects device-local heaps and their memory types. It reports `Unified` only when every device-local heap has a host-visible memory type, `Discrete` when any does not, and `Unknown` if no device-local heap is reported. This describes the exposed memory access topology, not the adapter name or device-type label.
- `Unknown` retains the safe `Default`-heap fallback.

`VfxMemoryEstimate.SelectBufferHeapType` opts read-only buffers into `Upload` on a `Unified` device. Any buffer requiring unordered access or acceleration-structure storage remains on `Default`; the persistent particle pool is GPU writable and therefore always uses `Default`, regardless of topology.

For a VFX pool, `VfxMemoryEstimate.ForParticles(count)` estimates `64 * count` resident bytes and one full-record read plus write (`128 * count` bytes) per compute dispatch. The bandwidth figure is a conservative admission estimate, not a hardware-counter measurement.

Pass a `VfxMemoryBudget` to `GpuParticlePool` to enforce a resident-byte cap and a per-frame dispatch-bandwidth cap:

```csharp
VfxMemoryEstimate estimate = VfxMemoryEstimate.ForParticles(particleCount);
var budget = new VfxMemoryBudget(maxResidentBytes, maxBandwidthBytesPerFrame);
using var particles = new GpuParticlePool(device, initialParticles, budget);
```

Construction reserves estimated memory before creating the GPU buffer and releases it on failure or disposal. Each `Dispatch` records its estimate against `device.CurrentFrameIndex` before command recording; dispatches beyond the configured limit fail immediately. Advancing the RHI frame index resets the CPU-only counter. This does not wait for GPU work or introduce per-frame GPU synchronization. Other VFX resources (including grids) can use the same `Reserve(estimate)` / `RecordDispatch(estimate, frameIndex)` API and dispose their reservation with their resource lifetime.

Budgets are opt-in. Existing constructors and backend allocator behavior remain unchanged.
