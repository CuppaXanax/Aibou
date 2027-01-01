; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AIBOU001 | Aibou.Shaders | Error | Unsupported shader construct or heap allocation
AIBOU010 | Aibou.Shaders | Error | Feature not supported in WGSL
AIBOU020 | Aibou.Shaders | Error | IfDefined applied to a constant buffer field
AIBOU021 | Aibou.Shaders | Error | Constant buffer layout mismatch
AIBOU030 | Aibou.Shaders | Error | Matrix multiplication with the * operator
AIBOU090 | Aibou.Shaders | Error | Shader contract identity is invalid
AIBOU091 | Aibou.Shaders | Error | Shader contract identity is duplicated
AIBOU092 | Aibou.Shaders | Error | Shader program composition is invalid
AIBOU093 | Aibou.Shaders | Error | Shader program composition is ambiguous
AIBOU094 | Aibou.Shaders | Error | Shader stage interfaces are incompatible
AIBOU095 | Aibou.Shaders | Error | Shader entry fallback is invalid
AIBOU096 | Aibou.Shaders | Error | Shader resource binding is invalid
AIBOU097 | Aibou.Shaders | Info | CPU inline setter unavailable for shader-only constant arrays
AIBOU098 | Aibou.Shaders | Error | Shader surface composition is invalid
AIBOU099 | Aibou.Shaders | Error | Runtime-only shader graph registration
AIBOU100 | Aibou.Shaders | Error | Invalid material declaration
AIBOU101 | Aibou.Shaders | Error | Unsupported material field
AIBOUM001 | Aibou.Models | Error | Invalid character model
AIBOUM002 | Aibou.Models | Error | Duplicate character model
