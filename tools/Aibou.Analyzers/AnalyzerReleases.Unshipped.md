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
