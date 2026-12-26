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

The report contains CPU and GPU pass timelines and a resource-lifetime/aliasing chart, plus accessible semantic tables as a non-visual equivalent, including table captions and row/column headers. It is self-contained, uses no network resources, and escapes graph-provided names. Diagnostics identify unused transient textures and configurable per-pass timing-budget overruns; the HTML links every warning to a suggested next action. Default per-pass budgets are 8 ms. Transient byte counts are estimates, not driver residency. GPU frame and pass timings refer to the most recently completed GPU frame and may lag the current CPU frame or be unavailable while timestamp queries are pending. Sequential graphics passes, concurrently recorded graphics batches, and async-compute passes all record per-pass GPU profile scopes on their executing queue whenever `IRhiDevice.SupportsTimestamps(RhiQueueType)` is true. Each profiled pass reports `HasGpuTiming`: passes without completed timestamp data (for example while queries are still in flight or on a queue without hardware timestamp support) report `HasGpuTiming == false`, zero GPU duration, and `—` in the HTML table rather than fabricated numbers. On D3D12, compute pass timings use the compute command queue's timestamp frequency and queue clock calibration against the graphics queue when available (falling back to compute-queue-relative start offsets when uncalibrated).

## Measuring a sequence and gating regressions

Use `Aibou.GameTest.Rendering` for a fixed measurement window. Start after host
startup, shader warm-up and at least the device's frame latency. Record on the
rendering thread after each completed frame, not inside a pass:

```csharp
var profile = new GameTestRenderProfile(renderer, "market-pan/device-A/high", frames: 120);
for (int i = 0; i < 120; i++)
{
    host.RunFrames(1);
    profile.RecordFrame();
}
profile.WriteJson("candidate.json");
```

Recording copies timing structs into preallocated storage (256 pass executions
per frame by default). Export allocates. Missing frames, duplicate frames,
overflow, output resizes and unfinished windows are errors. GPU observations
are latest-completed values, **not** synchronized CPU/GPU pairs. Use steady
workloads; the measurements include presentation on the CPU. Avoid live
readbacks during a benchmark. Asset bytes cover uploaded content, not total
device residency. Check `render.width`, `render.height` and `dropped` before
attributing a speedup to an optimization.

```powershell
dotnet run --file scripts\Compare-RenderProfiles.cs -c Release -- candidate.json `
    --baseline reference.json --min-samples 120 `
    --regression cpu.ms:p95=10 --regression gpu.ms:p95=10 `
    --limit gpu.ms:p99=16.67 --limit dropped:max=0 --limit pipeline.misses:max=0
exit $LASTEXITCODE
```

Omit gates to list the mean, nearest-rank p50/p95/p99, peak and signed p95
delta per metric. Copy a pass key from the table to gate one queue/view/pass,
e.g. `--limit 'gpu.ms/Graphics/-1/3/MainGeometryPass:p95=3'`. `--regression`
sets an allowed percentage increase; `--limit` is absolute. Use a scenario
label that distinguishes device, settings and workload. Backend, label, output
size and window length must match. Missing pass timestamps are `null`; a
measured zero-duration pass counts. Zero whole-frame GPU time is unavailable.
Missing metrics or insufficient observations (default 30) fail a
requested gate. Exit codes: 0 within limits, 1 gate failure, 2 invalid input.

The paired runner automatically checks zero dropped draws and zero pipeline
misses over 32 warmed frames for `RenderGraphCaptureGpuTests`. Each backend
gets `profile-<backend>.json` and `profile.txt`. Set timing thresholds on
controlled runners, not by comparing software Vulkan to hardware D3D12.

## Inspecting live resource contents

Content inspection is an explicit one-resource, one-frame request. Request a texture before rendering, then capture it immediately after that frame; a later frame expires the request. Single-sample RGBA8 and RGBA16F transient textures are previewed. The graph adds `CopySrc` usage to the selected transient resource as needed and excludes it from transient alias reuse for that frame, preserving early intermediate contents. Its pooled allocation may retain the copy-source capability. Imported and history textures must already support copy-source usage. A final lifetime check rejects any unexpectedly reused allocation.

```csharp
renderer.RequestRenderGraphResourceInspection(
    "InspectionTarget",
    viewIndex: -1,
    maxBytes: 8 * 1024 * 1024);
host.RunFrames(1);

RenderGraphResourceInspection? inspection = renderer.CaptureRenderGraphResourceInspection();
if (inspection is { Succeeded: true })
{
    inspection.WriteHtml(Path.Combine("captures", "resource.html"));
    RenderGraphRgba8Pixel center = inspection.GetTexturePixel(
        inspection.Width / 2,
        inspection.Height / 2);
}
else if (inspection is not null)
{
    Console.WriteLine($"{inspection.Status}: {inspection.Detail}");
}
```

Texture readback uses the backend's synchronous readback operation and can wait for the GPU. It is performed only when explicitly captured, never on the normal render path. The default limit is 8 MiB and the hard limit is 16 MiB; RGBA16F snapshots count eight bytes per pixel and over-limit textures fail without allocating pixel storage. The self-contained HTML preview supports clicking for exact RGBA8 or RGBA16F values and escapes resource names. HDR previews use Reinhard tone mapping for display only. `Data` contains tightly packed top-to-bottom RGBA8 bytes; `HalfData` and `GetTexturePixelRgba16Float` preserve the original half-float channels without clamping or conversion.

`RenderGraphResourceInspection.CaptureBufferRange(device, readbackBuffer, offset, length)` provides a similarly bounded byte snapshot for backend-supported readback buffers. It does not wait for completion; the caller must ensure the buffer's GPU writes are complete and the handle remains valid. Regular GPU buffers and render-graph resources are not implicitly copied into temporary staging buffers.

## Preserving captures

GPU integration tests write one HTML report per backend only when `AIBOU_CREATIVE_CAPTURES` is set. Point it at a developer-owned artifact directory before running the tests; the tests do not create capture output by default.

```powershell
$env:AIBOU_CREATIVE_CAPTURES = 'D:\captures\aibou'
dotnet test tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureGpuTests"
```

## Focused selectors

```powershell
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureTests|FullyQualifiedName~RenderGraphCapacityTests"
dotnet test tests\Aibou.IntegrationTests\Aibou.IntegrationTests.csproj --no-restore -m:1 --filter "FullyQualifiedName~RenderGraphCaptureGpuTests"
```

The GPU selector uses paired D3D12 and Vulkan cases. For [software-only Vulkan validation](frame-comparison.md#collect-paired-evidence-on-windows), use `Test-RendererPair.ps1` with `-Cases RenderGraphCaptureGpuTests`. Software timestamps verify the capture workflow, not hardware performance.
