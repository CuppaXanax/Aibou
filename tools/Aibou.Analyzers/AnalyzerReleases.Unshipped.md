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
AIBOU021 | Aibou.Ownership | Warning | Borrowed values escaping through aliases, fields, returns, or closures
AIBOU022 | Aibou.Ownership | Warning | Borrowed values passed to ownership-taking parameters
AIBOU023 | Aibou.Ownership | Warning | Ignored owned results
AIBOU024 | Aibou.Ownership | Warning | Owned locals not disposed or transferred
AIBOU025 | Aibou.Lifetime | Warning | Frame-scoped values escaping through aliases, fields, or returns
AIBOU026 | Aibou.Lifetime | Warning | Frame-scoped values used after an await
AIBOU027 | Aibou.Threading | Warning | Thread-affine API access outside thread-affine code
AIBOU028 | Aibou.Ownership | Warning | Ignored must-dispose results
AIBOU029 | Aibou.Ownership | Warning | Must-dispose locals not disposed or transferred
AIBOU030 | Aibou.Ownership | Warning | Owned parameters not disposed or transferred
