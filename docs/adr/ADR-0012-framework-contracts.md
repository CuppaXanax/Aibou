# ADR-0012: Framework contracts and conditional adoption

## Status

Accepted direction. `M1.REFACTOR.PLAN.MD` tracks enforcement separately.

## Context

The same engine must support a tiny browser game, a desktop game, a tool with
multiple previews and a headless simulation. An optional feature that imposes
startup memory, process state or a framework dependency on all four is not
actually optional.

## Decision

1. **Pay for use.** Measure cold storage, resource creation and warmed work
   separately. An uninitialized graphics buffer does not excuse an unused CPU
   staging allocation. Test each composition floor from ADR-0009.
2. **Compose, then execute.** Prefer registration extensions and independent
   services over a mandatory base game class. Validate and order at startup,
   resolve once, then run compiled delegates or direct loops. Middleware belongs
   around a frame, import or request, not a vertex, entity or contact.
3. **Own exactly once.** Supplied instances are borrowed. Factories transfer
   ownership to the host unless a narrower lifetime explicitly takes it. Aliases
   do not transfer ownership. Stop dependent work before releasing dependencies;
   partial startup must unwind too.
4. **Specify execution.** Document which clock advances each system, the units
   of every duration, and which phase or thread may mutate state. Prepare data
   asynchronously, publish at an explicit boundary, retire after readers finish.
5. **Distinguish constants from policy.** Mathematical and ABI constants stay
   fixed. Validate capacities before allocating. Distinguish live tuning from
   settings requiring resource recreation. Every bounded operation defines what
   happens on overflow: retry, coalesce, reject or deliberately drop with a
   visible counter. Never silently lose a required command.
6. **Ask for capabilities.** Backend names are diagnostic labels, not a dispatch
   mechanism. Keep mutable state per host or device. A platform that only
   supports one active callback owner must reject a second owner and cleanly detach.
7. **Keep data-oriented execution.** Convenience methods preserve explicit
   storage and lifetime. Favor spans for synchronous views, owned memory across
   awaits, pools only where outstanding borrows can be bounded and returned.
   Validate SIMD kernels against a reference implementation. Keep deterministic
   state independent of wall time, logging and metric listeners.
8. **Design for AOT and observability.** Prefer generated serialization and
   metadata. Check trimmed and native consumers, not just analyzer flags.
   Instrument boundaries, measure disabled overhead, and isolate optional sinks.
9. **Treat the public API as a product.** Internal is the default. Preview
   surfaces are explicitly documented; use `ExperimentalAttribute` when callers
   must opt into instability. Stable surfaces require compatibility checks against
   the last shipped baseline. Describe ownership, thread, lifetime, allocation,
   units, errors and immediate/deferred effects where they matter. A baseline
   update records a decision, not proof that the change is compatible.

There are no quotas for interfaces, injected parameters, options, class size,
allocation-free methods, `ValueTask` or Microsoft.Extensions references. A
source check can identify a local mistake but cannot prove runtime cost.

## Preferred toolkit

Use the BCL first and Cysharp as a preferred optional toolkit. Use released,
pinned packages, never a path to a developer's checkout. Keep `R3` at UI
boundaries and `MemoryPack` in versioned level serialization. Do not change
wire or file formats just to standardize library names.

Reference ZLogger, Microsoft.Extensions.Logging and ZLinq directly from the
consumer, not from Core. No Aibou-specific adapter is needed:

```csharp
using Aibou.GameApplication;
using Microsoft.Extensions.Logging;
using ZLinq;
using ZLogger;

using var app = GameApplicationBuilder.Create(args)
    .ConfigureHost(host => host.AddSingleton<ILoggerFactory>(_ =>
        LoggerFactory.Create(logging => logging.AddZLoggerConsole())))
    .Build();
var log = app.Host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("game");
int[] sizes = [32, 0, 128];
int bytes = sizes.AsValueEnumerable().Where(static n => n > 0).Sum();
log.ZLogInformation($"Pending upload: {bytes} bytes");
app.RunFrames(1);
```

The host disposes the logger factory created by the registration. When using
Microsoft Generic Host, configure its logging builder instead. `AsValueEnumerable`
is a compile-time choice, not a global LINQ replacement.

On Windows ARM64 (.NET 11.0.1), the mesh residency filter and byte sum gave
the following mean times. Setup checked all three sums for equality. These are
local in-process measurements, not portable thresholds.

| Meshes | Span loop | LINQ | ZLinq |
|---:|---:|---:|---:|
| 32 | 13.92 ns | 63.33 ns | 15.73 ns |
| 1,024 | 393.52 ns | 2,034.10 ns | 510.49 ns |
| 16,384 | 6,414.34 ns | 32,392.31 ns | 8,190.66 ns |

The span loop and ZLinq had no measured managed allocations; LINQ allocated
48-49 bytes per operation. Keep the simple loop in a kernel like this. ZLinq
is useful when query composition improves readability and allocations matter.

```powershell
dotnet run -c Release --project tests\Aibou.Benchmarks -- --filter '*UploadQueryBenchmarks*' --inProcess --iterationTime 100 --iterationCount 5 --warmupCount 3
```

Before porting other queries, check byte-for-byte results, allocations, throughput,
browser download and Native AOT size. Prefer a span loop for simple kernels.
Use frozen collections for repeatedly queried immutable tables only when their
construction cost amortizes. Measure parsers before adopting `SearchValues`,
and compare channels or pipelines to existing bounded queues before replacing
them. Keep `Task` unless synchronous hits justify `ValueTask`. Prefer
source-generated System.Text.Json for public JSON until an alternative passes
format, diagnostics, size and compatibility tests.

## Verification

The [engineering standard](../engineering-standard.md) distinguishes build
errors from review advice. Require explicit control flow for effects while
retaining value-oriented C#. Mark ownership and execution boundaries at the
API rather than encoding exceptions by project or method name in an analyzer.
These are local checks, not a borrow checker or a replacement for runtime
thread, capacity and disposal invariants.

Local compile-time constraints belong in analyzers. Evaluated dependency edges
and public API changes belong in build gates. Test lifetimes, cancellation,
overflow, deterministic replay and resource creation against observable effects.
Use controlled hardware for frame percentiles and time regressions. A hosted
runner's timings are evidence for investigation, not a portable frame budget.
