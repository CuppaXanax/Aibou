using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// A cache-friendly description of a diagnostic that does not hold on to compilation objects.
    /// </summary>
    internal sealed record DiagnosticInfo(
        string Id,
        string Message,
        string? FilePath,
        int SpanStart,
        int SpanLength,
        int StartLine,
        int StartCharacter,
        int EndLine,
        int EndCharacter)
    {
        public static DiagnosticInfo Create(string id, string message, Location? location)
        {
            if (location is null || !location.IsInSource)
            {
                return new DiagnosticInfo(id, message, null, 0, 0, 0, 0, 0, 0);
            }

            FileLinePositionSpan line = location.GetLineSpan();
            return new DiagnosticInfo(
                id,
                message,
                location.SourceTree?.FilePath ?? line.Path,
                location.SourceSpan.Start,
                location.SourceSpan.Length,
                line.StartLinePosition.Line,
                line.StartLinePosition.Character,
                line.EndLinePosition.Line,
                line.EndLinePosition.Character);
        }

        public Diagnostic ToDiagnostic()
        {
            Location location = FilePath is null
                ? Location.None
                : Location.Create(
                    FilePath,
                    new TextSpan(SpanStart, SpanLength),
                    new LinePositionSpan(new LinePosition(StartLine, StartCharacter), new LinePosition(EndLine, EndCharacter)));
            return Diagnostic.Create(ShaderDiagnostics.Get(Id), location, Message);
        }

        public string Key => string.Concat(Id, "|", FilePath ?? string.Empty, "|", SpanStart.ToString(), "|", Message);
    }

    /// <summary>
    /// The diagnostic descriptors reported by the Aibou shader generator.
    /// </summary>
    internal static class ShaderDiagnostics
    {
        public const string Category = "Aibou.Shaders";

        public static readonly DiagnosticDescriptor Unsupported = new(
            "AIBOU001",
            "Unsupported shader construct",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Shader code cannot allocate on the heap or use C# features that have no HLSL or WGSL equivalent.");

        public static readonly DiagnosticDescriptor WgslUnsupported = new(
            "AIBOU010",
            "Feature not supported in WGSL",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "The shader uses a feature that is not supported by WGSL. Generated artifacts are omitted for languages that cannot implement declared or inferred shader features.");

        public static readonly DiagnosticDescriptor IfDefinedOnConstantBufferField = new(
            "AIBOU020",
            "IfDefined cannot be applied to a constant buffer field",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Constant buffer layouts must not depend on preprocessor defines.");

        public static readonly DiagnosticDescriptor ConstantBufferLayoutMismatch = new(
            "AIBOU021",
            "Constant buffer layout mismatch",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "The C# sequential layout of a constant buffer structure must match HLSL constant buffer packing and WGSL uniform layout rules. Add explicit padding fields.");

        public static readonly DiagnosticDescriptor MatrixMultiplyOperator = new(
            "AIBOU030",
            "Use ShaderMath.Mul for matrix products",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "The * operator between matrices or between a matrix and a vector has different meanings in HLSL and WGSL.");

        public static readonly DiagnosticDescriptor InvalidStableId = new(
            "AIBOU090",
            "Shader contract identity is invalid",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Explicit shader contract IDs must use canonical GUID format; omitted IDs are derived from stable logical names.");

        public static readonly DiagnosticDescriptor DuplicateStableId = new(
            "AIBOU091",
            "Shader contract identity is duplicated",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Shader contract assets, entries, programs, surfaces, and resources must have unique stable IDs.");

        public static readonly DiagnosticDescriptor InvalidComposition = new(
            "AIBOU092",
            "Shader program composition is invalid",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "A declared shader program must refer to compatible, uniquely identified entries.");

        public static readonly DiagnosticDescriptor AmbiguousComposition = new(
            "AIBOU093",
            "Shader program composition is ambiguous",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Multiple entries could form a program. Declare each intended composition explicitly.");

        public static readonly DiagnosticDescriptor IncompatibleStageInterface = new(
            "AIBOU094",
            "Shader stage interfaces are incompatible",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Adjacent stages in a shader program must have compatible input and output semantics, types, and interpolation.");

        public static readonly DiagnosticDescriptor InvalidFallback = new(
            "AIBOU095",
            "Shader entry fallback is invalid",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Explicit shader entry fallbacks must form acyclic, stage- and interface-compatible chains that do not add feature requirements.");

        public static readonly DiagnosticDescriptor InvalidBinding = new(
            "AIBOU096",
            "Shader resource binding is invalid",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Shader bindings require supported resource types, compatible access, and unique nonnegative logical and native slots.");

        public static readonly DiagnosticDescriptor InlineSetterUnavailable = new(
            "AIBOU097",
            "Inline shader constant setter is unavailable",
            "{0}",
            Category,
            DiagnosticSeverity.Info,
            isEnabledByDefault: true,
            description: "Shader-only fixed arrays have no corresponding CPU payload storage; use an explicit CPU-mirrored payload and upload path.");

        public static readonly DiagnosticDescriptor InvalidSurfaceComposition = new(
            "AIBOU098",
            "Shader surface composition is invalid",
            "{0}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Surface pass overrides must use a compatible graphics program, color attachment contract, and standard mesh vertex input layout.");

        public static readonly DiagnosticDescriptor InvalidMaterial = new(
            "AIBOU100", "Invalid material declaration", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UnsupportedMaterialField = new(
            "AIBOU101", "Unsupported material field", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

        public static DiagnosticDescriptor Get(string id) => id switch
        {
            "AIBOU001" => Unsupported,
            "AIBOU010" => WgslUnsupported,
            "AIBOU020" => IfDefinedOnConstantBufferField,
            "AIBOU021" => ConstantBufferLayoutMismatch,
            "AIBOU030" => MatrixMultiplyOperator,
            "AIBOU090" => InvalidStableId,
            "AIBOU091" => DuplicateStableId,
            "AIBOU092" => InvalidComposition,
            "AIBOU093" => AmbiguousComposition,
            "AIBOU094" => IncompatibleStageInterface,
            "AIBOU095" => InvalidFallback,
            "AIBOU096" => InvalidBinding,
            "AIBOU097" => InlineSetterUnavailable,
            "AIBOU098" => InvalidSurfaceComposition,
            "AIBOU100" => InvalidMaterial,
            "AIBOU101" => UnsupportedMaterialField,
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
    }
}
