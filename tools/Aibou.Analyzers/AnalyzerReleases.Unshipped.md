; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AIBOU001 | Aibou.Architecture | Warning | Vendor or backend name leaked into a vendor-agnostic assembly
AIBOU002 | Aibou.Architecture | Warning | Multiple top-level types declared in a single source file
AIBOU004 | Aibou.Architecture | Warning | Backend shader language name leaked into a higher-level assembly
AIBOU005 | Aibou.Portability | Warning | Hardcoded absolute filesystem path is not allowed
AIBOU006 | Aibou.Shaders | Warning | Raw C# shader literals
AIBOU007 | Aibou.Architecture | Warning | Backend-name dispatch
AIBOU008 | Aibou.Correctness | Warning | Ignored mandatory results
AIBOU009 | Aibou.Performance | Warning | Hot-path service resolution
AIBOU010 | Aibou.Threading | Warning | Blocking frame operations
AIBOU011 | Aibou.Performance | Warning | Demonstrable managed allocations
AIBOU012 | Aibou.Architecture | Warning | Mutable host-scoped static state
AIBOU013 | Aibou.Determinism | Warning | Deterministic wall-clock access
AIBOU014 | Aibou.Threading | Warning | Unowned asynchronous work
AIBOU015 | Aibou.World | Warning | Structural mutation outside commit contexts
AIBOU016 | Aibou.Performance | Warning | Hot-path delegate capture
AIBOU017 | Aibou.Api | Warning | Mutable public collections
AIBOU018 | Aibou.Architecture | Warning | Portable-to-platform implementation dependencies
AIBOU019 | Aibou.Documentation | Warning | Placeholder documentation
AIBOU020 | Aibou.Maintainability | Warning | Unjustified suppressions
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
