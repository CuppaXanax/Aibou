# Render-graph capture and diagnostics

The renderer exposes an opt-in snapshot for investigating pass order, CPU command recording, GPU timings, texture lifetimes, declared resource states, and copies. Snapshot creation and HTML generation allocate, so request them only when debugging; normal rendering does not serialize a graph or build a report.

```csharp
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;

// Call after a rendered frame, for example from a developer command or an acceptance test.
RenderGraphCapture capture = renderer.CaptureRenderGraph(
    cpuPassWarningThresholdMs: 8,
    gpuPassWarningThresholdMs: 8);
Directory.CreateDirectory("captures");
capture.WriteHtml(Path.Combine("captures", "render-graph.html"));
```

The snapshot is detached from the live graph. It includes every pass execution (including split-screen views), sorted pass index and stage, recording queue, CPU and GPU intervals, resource descriptions and estimated allocations, lifetimes, aliasing, usages, copies, frame cost, and recommendations. `ToHtml()` returns the same standalone report as a string.

The report contains CPU and GPU pass timelines and a resource-lifetime/aliasing chart, plus accessible semantic tables as a non-visual equivalent, including table captions and row/column headers. It is self-contained, uses no network resources, and escapes graph-provided names. Diagnostics identify unused transient textures and configurable per-pass timing-budget overruns; the HTML links every warning to a suggested next action. Default per-pass budgets are 8 ms. Transient byte counts are estimates, not driver residency. GPU frame and pass timings refer to the most recently completed GPU frame and may lag the current CPU frame or be unavailable while timestamp queries are pending. Async-compute passes and concurrently recorded graphics batches do not currently have per-pass GPU scopes, so their GPU duration is zero.

## Preserving captures

GPU integration tests write one HTML report per backend only when `AIBOU_CREATIVE_CAPTURES` is set. Point it at a developer-owned artifact directory before running the tests; the tests do not create capture output by default.

```powershell
$env:AIBOU_CREATIVE_CAPTURES = 'D:\captures\aibou'
dotnet test tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureGpuTests"
```

## Focused selectors

```powershell
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureTests"
dotnet test tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureGpuTests"
```

The GPU selector uses paired D3D12 and Vulkan cases. For [software-only Vulkan validation](frame-comparison.md#collect-paired-evidence-on-windows), use `Test-RendererPair.ps1` with `-Cases RenderGraphCaptureGpuTests`. Software timestamps verify the capture workflow, not hardware performance.
