# Aibou framework engineering standard

Write an API a C# developer can discover and an implementation a systems
programmer can reason about. A caller should be able to answer four questions
without reading the backend: **who owns this, how long is it valid, where may
it run, and what happens when we run out of space or time?**

This is the review standard for first-party code, including changes made by
agents. [ADR-0012](adr/ADR-0012-framework-contracts.md) explains the architectural
decisions. A diagnostic catches a particular mistake; passing analysis isn't
proof of safety, determinism or zero allocation.

## Ten principles

1. **Make control flow explicit.** Use braces on branches and loops, even for
   early returns. Keep `else if` chains and one executable statement per line.
   Keep guards close to the operation they protect. Use blocks for lock,
   pinning and disposal scopes; a `using` declaration is fine when its enclosing
   scope is the intended lifetime.
2. **Use expressions for values and statements for effects.** Prefer pattern
   matching, pure switch expressions and simple projections. Don't hide a
   mutation, release or scheduling decision in a conditional expression.
   Replace nested ternaries with named steps or a switch. Prefer `TryGetValue`
   and `out` to assignment in a condition.
3. **Give each resource one owner.** State whether a parameter is borrowed,
   consumed or copied. Acquire, publish, retire and reclaim are different
   operations. Roll back partial acquisition on failure.
4. **Make allocation intentional and measurable.** Know which thread pays,
   which storage grows and which operation can block. Measure startup, peak,
   warmed frames and retirement separately.
5. **Structure concurrency.** Work needs an owner that observes faults,
   propagates cancellation and joins it before releasing dependencies.
   Bound queues and state what happens at capacity.
6. **Name the clock and execution phase.** Simulation consumes explicit time,
   ordered inputs and seeded randomness. External scheduling can use
   `TimeProvider`. Prepare off-thread; publish on the owning phase.
7. **Separate policy from invariants.** A matrix dimension is not an option;
   a streaming budget is. Name units, validate combinations at startup, and
   state whether a change is live or requires recreation.
8. **Compose at boundaries.** Configure services, delegates and middleware
   once. Don't resolve services per frame or add middleware per vertex,
   component, contact or draw. Keep low-level entry points available.
9. **Use modern C# deliberately.** Prefer the simplest construct with the
   required semantics. No quotas for interfaces, DI, `in`, `ValueTask`,
   inlining, maximum line counts or abstraction layers.
10. **Enforce what can be proved.** Use compiler diagnostics for local facts,
    behavioral tests for lifetimes and ordering, and real measurements for
    performance. An exception needs a narrow scope and a reason.

## What good C# looks like here

```csharp
public bool IsValid => Value != 0;

public static int BytesPerPixel(PixelFormat format) => format switch
{
    PixelFormat.R8 => 1,
    PixelFormat.Rgba8 => 4,
    _ => throw new ArgumentOutOfRangeException(nameof(format))
};
```

The switch selects a value. The following branch changes ownership. Give the
next maintainer a place to insert another step without changing its scope.

```csharp
if (!cache.Remove(key, out var resource))
{
    return;
}

retirementQueue.Retire(resource, lastUse);
```

Use `var` when the type is apparent. Use named arguments when a sequence of
boolean literals would make a caller guess; prefer an enum for mutually
exclusive modes. Keep expression-bodied properties and straightforward
forwarders. Prefer static lambdas when no capture is needed. Use primary
constructors for straightforward injection, not to disguise ownership.
Prefer null checks and nullable flow annotations over `!` when the compiler
can't see an invariant. Explain any remaining non-obvious invariant locally.

## Different work, different budgets

ShaderToy keeps Avalonia's private rendering contracts in `Aibou.Avalonia.Rhi` and Roslyn plus the
shared generator in `Aibou.ShaderToy.Compiler`. Neither depends on the shell or the platform heads.
Keep user code translation separate from execution, and keep compilation, editor invalidation and
explicit capture outside the steady-state viewport draw path. See [ADR-0040](adr/ADR-0040-avalonia-rhi-backend.md).

| Domain | Default contract |
|---|---|
| Frame and draw loops | Resolve once. No suspension or blocking. No managed allocation in an allocation-free region, including boxing, captured delegates and hidden argument arrays. |
| Deterministic simulation | Explicit tick and seeded streams. Define tie breaking and iteration order. Don't derive results from wall time, worker completion order, a dictionary's enumeration order or process-randomized hashes. |
| Rendering and native backends | Check byte counts, offsets, alignment, ABI layout and handle generation. Distinguish successful submission from completion. Recycle only after the last consumer retires. |
| Streaming and asset loading | Async I/O, bounded parallelism and bytes in flight. Share work without sharing a caller's cancellation lifetime. Publish prepared state atomically. |
| Startup and composition | Use builders, extension methods, validated options, DI, LINQ and generated factories. Prefer generated metadata when trimming or Native AOT matters. |
| Editor, cooker and tools | Optimize for clear workflows. LINQ, reflection where supported, async and DI are welcome. An editor's viewport still has a frame budget. |
| Tests and benchmarks | Favor readable arrangements. Keep setup, assertions, logging and sampling allocations outside the measured region. |

These are execution domains, not directory exemptions. A frame callback in a
tool has frame rules. Annotate the code that actually does the work. A marker
on a caller doesn't certify every callee.

## Lifetime and storage

Borrow a `ReadOnlySpan<T>` for a synchronous view. Prefer `scoped`, `ref struct`
and compiler escape checks where applicable. A `Memory<T>` slice can cross an
`await`, but it does not extend a pool lease. Transfer an explicit owner or
copy the data if the consumer outlives the lease. Never store a frame-arena
view for use next frame. Don't expose mutable backing collections as a
convenience; a read-only view is not a snapshot.

```csharp
byte[] storage = ArrayPool<byte>.Shared.Rent(count);
try
{
    await stream.ReadExactlyAsync(storage.AsMemory(0, count), cancellationToken);
    DecodeAndCopy(storage.AsSpan(0, count));
}
finally
{
    ArrayPool<byte>.Shared.Return(storage);
}
```

Validate `count` against a budget **before** renting. Bound stack storage
independently of input, allocate it outside loops, and initialize bytes before
reading them. Compute sizes from the representation being transferred:
`checked((long)elements.Length * Unsafe.SizeOf<Vertex>())`. Check the offset
first, then compare length with `capacity - offset` to avoid addition overflow.
For a packed upload use the packed length, not a second estimate of the layout.

Use small `readonly record struct` values freely. Measure large copies before
choosing `in`, `ref readonly` or reference storage; calling non-readonly members
on a readonly receiver can create defensive copies. Collection expressions
don't promise stack storage. LINQ isn't banned: choose a loop, span or value
query when the actual enumeration cost requires it.

Keep native pointers behind a typed boundary where practical. Pair acquisition
with deterministic disposal, including failure during construction. Use
`SafeHandle` where it fits. A finalizer is a fallback, not a scheduling policy.
Borrowed dependencies must outlive their consumers. A host owns factory
products, not caller-supplied instances or aliases of those products.

## Concurrency and failure

Do not call arbitrary user code, observers or synchronous metric listeners
under a lock. Capture the required state under a private lock, release it,
then notify. Don't lock on `this`, a string, a public object or a type.
Use the engine scheduler for frame jobs. Don't block the frame waiting for
I/O, task completion or a command that the frame itself must pump.

Use `Task` for shared work; use `ValueTask` for a measured synchronous fast
path with a single consumer. `async void` belongs at event boundaries only.
An explicit discard does not observe a fault. A detached operation needs an
owner, a stop mechanism and an error path. Shut down producers, drain or
cancel outstanding work, then free the storage it accesses.

Catch the exception you can handle. Preserve the original stack with `throw;`.
If best-effort teardown legitimately ignores a particular failure, explain
why the resource is already safe or what alternative cleanup runs. Don't
silently swallow a failed release or convert cancellation into success.

## Review and enforcement

`src` treats warnings as errors. The [rule ledger](../tools/Aibou.Analyzers/AnalyzerReleases.Unshipped.md)
lists individual diagnostics; `.editorconfig` sets repository severity. These
are the boundaries to use when adding an engine API:

| Contract | Build gate | Advisory or review |
| --- | --- | --- |
| Control flow | IDE0011 and AIBOU080 require braces and separate sibling statements where enabled. AIBOU050-059 flag deep conditional nesting, mutations in expressions, assignment conditions and groups of positional Boolean literals. | A pure switch, pattern, projection or simple forwarder is not a violation. Name options at the call site; use the Boolean argument fix for calls and constructors. |
| Execution | AIBOU009-016 and 018-020 check marked hot, frame, allocation-free, deterministic and mutation boundaries, static state, discarded tasks, platform references, documentation and suppression reasons. | AIBOU017 flags mutable collection APIs for review, including authoring DTOs. AIBOU060 flags possible growth, not a measured allocation. |
| Lifetime | AIBOU021-030 check annotated ownership, frame escape and thread-affine calls. | Aliasing and disposal checks are local, not path-sensitive. Await checks use source order. An affinity annotation does not schedule work or verify a thread ID. |
| Concurrency | AIBOU031-039 check `async void` outside visible event subscriptions, lock targets, direct delegate calls under locks, unbounded channels and marked frame/hot-path scheduling. | Review indirect callbacks, cancellation, fault observation and shutdown order separately. |
| Memory | AIBOU042-046 check resource-size conversions and visible pool/native release patterns. CA2000, CA2213, CA2012 and CA2014 cover disposal, `ValueTask` and stack allocation in loops. | AIBOU040-041 and 047-049 flag stack bounds, array arithmetic and potentially costly struct copies. Measure before changing representation. |
| Failure | CA2200 protects rethrows. AIBOU070-071 check unexplained empty catches and nullable collection-element forgiveness. | AIBOU072 highlights inline wait durations. Distinguish policy from an invariant before adding an option. |

For example, `[Borrowed] Stream output` lets a writer use the stream, not
dispose it or retain it. A factory returning `[return: Owned]` hands the
caller a cleanup obligation. Use `using` or pass it to a parameter marked
`[TransfersOwnership]`. Mark a resource type `[MustDispose]` when acquisition
normally requires cleanup. Prefer `scoped`, `ref struct` and spans whenever
the compiler can express the lifetime. `[FrameScoped]` and `[ThreadAffine]`
describe additional engine constraints; none of these attributes changes
CLR semantics.

Keep generated and third-party sources out of mechanical edits. Change the
generator rather than editing its output. Never weaken a gate merely to make
a migration pass. For unavoidable exceptions, prefer the smallest possible
scope, name the rule, give a concrete justification and restore it immediately.
Treat a false positive as an analyzer regression: add a negative example.

For a rule change, exercise both the offending pattern and the idiomatic
alternative. For a resource change, exercise failure, cancellation and repeated
disposal. For a frame change, separate calling-thread, worker, native and GPU
measurements. See [performance contracts](performance-baseline.md) and
[diagnostics](diagnostics.md) for the commands and the limits of those numbers.
