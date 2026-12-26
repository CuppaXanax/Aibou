# Device-aware renderer quality

The RHI reports adapter capabilities through `RhiDeviceCapabilities`. Its
`Classification` summarizes the reported memory topology and dedicated-memory
size into a coarse device class, a conservative recommended GPU-memory budget,
and a heuristic bandwidth estimate. These are planning estimates, not live
driver memory-budget queries or performance guarantees. Vulkan reports the
device-local heap capacity; D3D12 reports the selected adapter's dedicated
video memory. WebGPU does not expose a portable capacity, so its estimate stays
unknown unless the application supplies a budget.

Existing `RendererOptions` defaults are unchanged. Quality profiles are
explicit opt-ins:

```csharp
var options = new RendererOptions()
    .UseMobileQuality(); // lower internal resolution and smaller effects
// Or: new RendererOptions().UseDesktopQuality();
```

The mobile and desktop methods are fluent starting configurations. When the
renderer is constructed, it applies the active RHI capabilities, then reports
its final choices in `RendererSubsystem.QualitySelection`. `Features` contains
the selected state and a reason for support fallbacks and budget downgrades.
`EstimatedMemoryBytes` models render targets, histories, shadow atlases, and
effect resources. `EstimatedBandwidthBytesPerFrame` estimates target traffic;
the per-second estimate uses 60 frames/second. These deliberately conservative
estimates are intended to choose quality tiers, not replace backend allocation
accounting.

Set `GpuMemoryBudgetBytes` to override the profile's recommended budget. When a
budget is exceeded, optional GI, ray tracing, atmospheric/reflection/post
effects, shadow resolutions, and internal render resolution are downgraded in
a deterministic order. If no profile or explicit budget is selected, the
renderer preserves existing settings.

For lower-capability path testing, `ConstrainDeviceCapabilities` accepts
`RhiDeviceCapabilityLimits`. The renderer uses the intersection of those
ceilings and the actual device: tier values and limits can only decrease, and
boolean support can only be removed. A limit never adds hardware support.
This setting affects renderer planning and emulation; direct calls to the RHI
device continue to report and use its real capabilities.
