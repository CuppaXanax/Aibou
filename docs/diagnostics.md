# Diagnostics and profiling

Aibou exposes diagnostics through .NET `Meter`, `ActivitySource`, and `EventSource` APIs. Instrumentation is opt-in at collection time: without a `MeterListener`, `ActivityListener`, or EventPipe consumer, the hot-path diagnostics checks do not allocate. The bounded `FrameProfiler` and `PerfettoTraceRecorder` can also be used directly by tools or tests.

## Metrics

| Meter | Instrument | Meaning |
|---|---|---|
| `Aibou.Core` | `aibou.frame.count` | Completed frames. |
| `Aibou.Core` | `aibou.frame.duration` | CPU frame duration in milliseconds. |
| `Aibou.Core` | `aibou.frame.managed_allocated` | Managed allocation bytes observed in frames. |
| `Aibou.Core` | `aibou.jobs.dispatch.count` | Parallel job dispatches. |
| `Aibou.Core` | `aibou.jobs.wait.duration` | Time spent waiting for parallel jobs in milliseconds. |
| `Aibou.Core` | `aibou.memory.bytes` | Tracked memory changes, with the memory domain as a tag. |
| `Aibou.Core` | `aibou.memory.budget_exceeded` | Memory budget exceedance events. |
| `Aibou.World` | `aibou.world.entity.count` | Active entity count per live world (`world.id` is an opaque process-local identifier). |
| `Aibou.Development` | `aibou.development.reload.change` | Hot-reload changes processed, tagged by asset kind. |
| `Aibou.Development` | `aibou.development.reload.duration` | Synchronous hot-reload dispatch time in milliseconds. |
| `Aibou.Development` | `aibou.development.reload.error` | Asynchronous hot-reload failures, tagged by asset kind. |

Use the meter name to select engine metrics in a `MeterListener`, OpenTelemetry metrics pipeline, or `dotnet-counters`. GPU and content pipeline instruments are provided by their respective subsystems.

## Activities and EventSource

`Aibou.Core` is the frame activity source; `Aibou.Development` emits hot-reload change and asynchronous reload activities. `Aibou-Core` is the EventSource provider, with verbose frame-completion and warning memory-budget events. `PerfettoTraceRecorder` writes bounded CPU spans, GPU spans, and counters as Chrome Trace JSON for loading in Perfetto or `chrome://tracing`.

## Runtime collection

Start the application normally, then use its process ID:

```powershell
dotnet-counters monitor --process-id <pid> --counters Aibou.Core,Aibou.World,Aibou.Development
dotnet-trace collect --process-id <pid> --providers Aibou-Core,System.Diagnostics.DiagnosticSource
dotnet-gcdump collect --process-id <pid> --output aibou-heap.gcdump
dotnet-gcdump report aibou-heap.gcdump
```

`dotnet-counters` verifies live meter output, `dotnet-trace` captures EventSource and activity data, and `dotnet-gcdump` captures a managed heap snapshot for offline inspection. Keep heap dumps local; they can contain application data.

## Regression checks

`Aibou.UnitTests` verifies frame and job instruments through `MeterListener`, entity gauge values across reset and shutdown, hot-reload metrics and activities, and Perfetto JSON output. Job scheduler allocation tests also exercise dispatches with no diagnostics listener to ensure instrumentation remains allocation-free when disabled.
