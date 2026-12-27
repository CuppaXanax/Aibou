# Device-aware renderer quality

The RHI reports adapter capabilities through `RHIDeviceCapabilities`. Its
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
// Or opt in to a profile selected after device classification:
// new RendererOptions().UseAutomaticQuality();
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

`UseAutomaticQuality()` chooses desktop quality for discrete and high-performance
classes. Integrated, mobile, unknown, and software classifications use the
conservative mobile profile. This is opt-in; plain `RendererOptions` retain
existing defaults. Capability constraints are applied before this decision.
The mobile constraint also sets a mobile ceiling on the quality classification
without changing reported memory topology or granting hardware features.

Set `GpuMemoryBudgetBytes` and/or `GpuBandwidthBudgetBytesPerSecond` to enforce
application budgets. With a profile, omitted budgets use conservative device
estimates (75% of estimated render-target bandwidth for headroom). When either
budget is exceeded, optional GI, ray tracing, atmospheric/reflection/post
effects, shadow resolutions, and render resolution are downgraded in a
deterministic order. Resolution scaling can start from full output resolution;
output dimensions remain unchanged. `QualitySelection.BudgetsMet` and
`UnmetBudgetReasons` report budgets that remain unsatisfied at the minimum
render resolution. `MaximumRenderScale` is also the dynamic-resolution ceiling,
so recovery cannot undo profile- or budget-driven scaling. If no profile or
explicit budget is selected, the renderer preserves existing settings.

For lower-capability path testing, `ConstrainDeviceCapabilities` accepts
`RHIDeviceCapabilityLimits`. The renderer uses the intersection of those
ceilings and the actual device: tier values and limits can only decrease, and
boolean support can only be removed. A limit never adds hardware support.
This setting affects renderer planning and emulation; direct calls to the RHI
device continue to report and use its real capabilities. Shader descriptor
layouts also remain those of the physical backend, not the emulated tier.

## Reproduce a constrained frame

In the existing `AddStandard3DRenderer` configuration callback, set the output
size before applying a preset. This example deliberately budgets below the
mobile preset's initial target traffic:

```csharp
builder.AddStandard3DRenderer(options =>
{
    options.Width = 640;
    options.Height = 360;
    options.GpuBandwidthBudgetBytesPerSecond = 800_000_000;
    options.UseAutomaticQuality()
        .ConstrainDeviceCapabilities(RHIDeviceCapabilityLimits.Mobile);
});
```

After startup, inspect `renderer.QualitySelection.Features` and
`renderer.QualitySelection.UnmetBudgetReasons`. The output stays 640 by 360;
`renderer.Options.RenderWidth` and `RenderHeight` give the actual internal
size. The budget model runs at selection time, not continuously. It does not
cap uploaded content, custom passes or allocations made directly through the
RHI. Use [multi-frame profiling](../rendering/render-graph-diagnostics.md#measuring-a-sequence-and-gating-regressions)
to check timing, allocations and internal resolution independently.

For the [paired acceptance runner](../rendering/frame-comparison.md#collect-paired-evidence-on-windows),
select `-Cases ConstrainedAutomaticQuality,RenderGraphCaptureGpuTests,DataInterfaceGpuTests`.
The first case checks actual constrained rendering and dynamic resolution;
the others cover graph reports, texture previews and particle-buffer ranges.
`RendererQualityProfileIntegrationTests` separately checks fallback decisions
with a null WebGPU bridge, not a browser GPU.
