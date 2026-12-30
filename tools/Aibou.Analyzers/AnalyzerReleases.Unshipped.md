; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AIBOU087 | Aibou.World | Warning | Suspension or blocking inside world system execution
AIBOU088 | Aibou.World | Info | World mutation after external suspension without frame re-entry
AIBOU001 | Aibou.Architecture | Warning | Vendor or backend name leaked into a vendor-agnostic assembly
AIBOU002 | Aibou.Architecture | Warning | Multiple top-level types declared in a single source file
AIBOU004 | Aibou.Architecture | Warning | Backend shader language name leaked into a higher-level assembly
AIBOU005 | Aibou.Portability | Warning | Hardcoded absolute filesystem path is not allowed
AIBOU006 | Aibou.Shaders | Warning | Raw C# shader literals
AIBOU007 | Aibou.Architecture | Info | Backend-name dispatch
AIBOU008 | Aibou.Correctness | Info | Ignored mandatory results
AIBOU009 | Aibou.Performance | Info | Hot-path service resolution
AIBOU010 | Aibou.Threading | Info | Blocking frame operations
AIBOU011 | Aibou.Performance | Info | Explicit and non-empty implicit arrays, boxing, capturing closures, and allocating LINQ in allocation-free methods
AIBOU012 | Aibou.Architecture | Info | Mutable host-scoped static state
AIBOU013 | Aibou.Determinism | Info | Wall-clock and random sources plus unordered iteration; System.Random is flagged even when seeded because cross-runtime sequences are not guaranteed
AIBOU014 | Aibou.Threading | Info | Ignored task-returning work, with Task.Run ownership handled separately in frame-thread methods
AIBOU015 | Aibou.World | Info | Structural mutation outside commit contexts
AIBOU016 | Aibou.Performance | Info | Hot-path delegate capture
AIBOU017 | Aibou.Api | Info | Mutable public collections
AIBOU018 | Aibou.Architecture | Info | Portable-to-platform implementation dependencies
AIBOU019 | Aibou.Documentation | Info | Placeholder documentation
AIBOU020 | Aibou.Maintainability | Info | Suppressions without a meaningful explanation
AIBOU021 | Aibou.Ownership | Warning | Borrowed values escaping through aliases, fields, returns, or closures
AIBOU022 | Aibou.Ownership | Warning | Borrowed values disposed or passed to ownership-taking parameters
AIBOU023 | Aibou.Ownership | Warning | Ignored owned results
AIBOU024 | Aibou.Ownership | Warning | Owned locals not disposed or transferred
AIBOU025 | Aibou.Lifetime | Warning | Frame-scoped values escaping through aliases, fields, or returns
AIBOU026 | Aibou.Lifetime | Warning | Frame-scoped values used after an await
AIBOU027 | Aibou.Threading | Warning | Thread-affine API access outside thread-affine code
AIBOU028 | Aibou.Ownership | Warning | Ignored must-dispose results
AIBOU029 | Aibou.Ownership | Warning | Must-dispose locals not disposed or transferred
AIBOU030 | Aibou.Ownership | Warning | Owned parameters not disposed or transferred
AIBOU040 | Aibou.Memory | Info | Advisory for oversized or data-dependent stack allocation sizes
AIBOU041 | Aibou.Memory | Info | Advisory for unchecked arithmetic in array allocation lengths
AIBOU042 | Aibou.Memory | Warning | Unchecked arithmetic before GPU/native resource-size conversion
AIBOU043 | Aibou.Memory | Warning | ArrayPool buffer with no matching return in its method
AIBOU044 | Aibou.Memory | Warning | MemoryPool owner with no visible disposal or ownership transfer
AIBOU045 | Aibou.Memory | Warning | NativeMemory allocation with no visible release in its type
AIBOU046 | Aibou.Memory | Warning | AllocHGlobal allocation with no visible release in its type
AIBOU047 | Aibou.Performance | Info | Large value type passed by value
AIBOU048 | Aibou.Performance | Info | Large value type returned by value
AIBOU049 | Aibou.Performance | Info | Large value type copied by assignment
AIBOU031 | Aibou.Threading | Warning | Async void outside a real event handler
AIBOU032 | Aibou.Threading | Warning | Locking this or an implicit instance receiver
AIBOU033 | Aibou.Threading | Warning | Locking a Type object
AIBOU034 | Aibou.Threading | Warning | Lock target is externally mutable or unstable
AIBOU035 | Aibou.Threading | Warning | Delegate callback invoked while holding a lock
AIBOU036 | Aibou.Threading | Warning | Unbounded channel creation
AIBOU037 | Aibou.Threading | Warning | Task.Run from a FrameThreadOnly method
AIBOU038 | Aibou.Threading | Warning | Thread.Sleep from a HotPath method
AIBOU039 | Aibou.Threading | Warning | Task.Run from a HotPath method
AIBOU050 | Aibou.Maintainability | Warning | Nested conditional expressions
AIBOU051 | Aibou.Maintainability | Warning | Side effects in conditional expressions
AIBOU052 | Aibou.Maintainability | Warning | Assignments in conditions except conventional while-read idioms
AIBOU053 | Aibou.Maintainability | Warning | Complex effectful expression bodies
AIBOU054 | Aibou.Maintainability | Warning | Positional Boolean literals in method calls
AIBOU055 | Aibou.Maintainability | Warning | Positional Boolean literals in constructor calls
AIBOU056 | Aibou.Maintainability | Warning | Positional Boolean literals in delegate calls
AIBOU057 | Aibou.Maintainability | Warning | Positional Boolean literals in constructor initializers
AIBOU058 | Aibou.Maintainability | Warning | Positional Boolean literals in attributes
AIBOU059 | Aibou.Maintainability | Warning | Method calls with three or more positional Boolean literals
AIBOU060 | Aibou.Performance | Info | Advisory for collection operations that may grow managed storage in allocation-free methods
AIBOU070 | Aibou.Correctness | Warning | Empty catch blocks without documented rationale
AIBOU071 | Aibou.Correctness | Warning | Null-forgiven nullable collection elements
AIBOU072 | Aibou.Maintainability | Info | Inline duration literals passed directly to wait operations
AIBOU073 | Aibou.Maintainability | Info | Unnamed capacity or configuration key
AIBOU080 | Aibou.Maintainability | Info | Executable statements sharing a line
AIBOU081 | Aibou.World | Warning | Direct ECS component-table access missing from a system's access declaration
AIBOU082 | Aibou.Architecture | Warning | Direct use of generated shader language fields outside rendering or backend code
AIBOU083 | Aibou.Shaders | Error | Direct game-side shader artifact selection or inspection
AIBOU084 | Aibou.Shaders | Error | Game-side duplication of shader physical resource bindings
AIBOU085 | Aibou.Shaders | Error | Shader variants constructed or compiled outside generated contracts
AIBOU086 | Aibou.Shaders | Error | Source shader compiler registered in a packaged game
