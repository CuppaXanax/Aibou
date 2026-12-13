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
            description: "The shader targets WGSL but uses a feature that WGSL does not support. Restrict the shader to ShaderTargets.Hlsl or use [ShaderBinding(..., BindlessIndexField = ...)].");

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

        public static DiagnosticDescriptor Get(string id) => id switch
        {
            "AIBOU001" => Unsupported,
            "AIBOU010" => WgslUnsupported,
            "AIBOU020" => IfDefinedOnConstantBufferField,
            "AIBOU021" => ConstantBufferLayoutMismatch,
            "AIBOU030" => MatrixMultiplyOperator,
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
    }
}
