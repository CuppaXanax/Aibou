extern alias Translator;

using System.Collections.Immutable;
using System.Text;
using Aibou.Shaders;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using ShaderTranslator = Translator::Aibou.Shaders.Generator.ShaderTranslator;

namespace Aibou.ShaderToy.Compiler;

/// <summary>Translates shader members only. Never emits, loads or invokes a user assembly.</summary>
public sealed class ShaderCompilerService : IShaderCompilerService
{
    public const int BuiltinBytes = 80;
    private static readonly Lazy<CSharpCompilation> Template = new(CreateTemplate);
    private static readonly string[] Passes = ["BufferA", "BufferB", "BufferC", "BufferD", "Image"];
    private const string Prefix = """
        using System;
        using Aibou.Shaders;
        using Aibou.Shaders.Contracts;
        using static Aibou.Shaders.ShaderMath;
        sealed class SliderAttribute(float min, float max, float initial) : Attribute { }
        sealed class ColourAttribute(float r, float g, float b, float a = 1) : Attribute { }
        sealed class ToggleAttribute(bool initial) : Attribute { }
        sealed class PointAttribute(float x, float y) : Attribute { }
        [AibouShader("Live")]
        [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420000")]
        """;
    private const string Uniforms = """
        static partial class Live
        {
            public struct Uniforms
            {
                public Float2 Resolution;
                public float Time;
                public float Delta;
                public uint Frame;
                public uint Buttons;
                public Float2 Mouse;
                public Float2 Drag;
                public Float2 Press;
                public Float4 Date;
                public Float2 InverseResolution;
                public float Aspect;
                public float Speed;
        """;
    private const string Resources = """
            }
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420001"), ConstantBuffer, ShaderBinding(0, 0)] static Uniforms U;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420002"), ShaderBinding(1, 0)] static GpuTexture2D<Float4> A;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420003"), ShaderBinding(1, 1)] static GpuTexture2D<Float4> B;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420004"), ShaderBinding(1, 2)] static GpuTexture2D<Float4> C;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420005"), ShaderBinding(1, 3)] static GpuTexture2D<Float4> D;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420006"), ShaderBinding(1, 4)] static GpuTexture2D<Float4> Noise;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420007"), ShaderBinding(1, 5)] static GpuTexture2D<Float4> Picture;
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420008"), ShaderBinding(1, 6, Register = 0)] static GpuSampler Linear;
            public struct Vertex
            {
                [SvPosition] public Float4 Position;
                public Float2 Uv;
            }
            [ShaderEntry(ShaderStageKind.Vertex)]
            [ShaderAssetId("734bf080-3227-4f86-b8d8-2b561c420009")]
            static Vertex MainVS([SvVertexId] uint id)
            {
                Vertex v;
                v.Uv = new Float2((float)((id << 1) & 2u), (float)(id & 2u));
                v.Position = new Float4(v.Uv.x * 2f - 1f, 1f - v.Uv.y * 2f, 0f, 1f);
                return v;
            }
        """;

    private static CSharpCompilation CreateTemplate()
    {
        static MetadataReference Reference(string name)
        {
            using var image = typeof(ShaderCompilerService).Assembly.GetManifestResourceStream("Metadata." + name + ".dll")
                ?? throw new InvalidOperationException("Missing shader reference: " + name);
            return MetadataReference.CreateFromStream(image);
        }
        return CSharpCompilation.Create("Live", references: [Reference("System.Runtime"), Reference("Aibou.Shaders")],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
    }

    public Task<ShaderCompilation> CompileAsync(string text, CancellationToken cancellation) =>
        Task.Run(() => Compile(text, cancellation), cancellation);

    public static (CSharpCompilation Compilation, SyntaxTree Tree, int Position) EditorContext(string source, int offset)
    {
        const string header = "class Document {\n";
        var document = CSharpSyntaxTree.ParseText(header + source + "\n}").GetCompilationUnitRoot()
            .Members.OfType<ClassDeclarationSyntax>().First();
        var fields = document.Members.OfType<FieldDeclarationSyntax>()
            .Where(static field => field.Modifiers.Any(SyntaxKind.PublicKeyword) &&
                !field.Modifiers.Any(SyntaxKind.StaticKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword));
        string prefix = Prefix + "\n" + Uniforms + "\n" + string.Join("\n", fields) + "\n" + Resources + "\n";
        var tree = CSharpSyntaxTree.ParseText(prefix + source + "\n}");
        return (Template.Value.AddSyntaxTrees(tree), tree, prefix.Length + offset);
    }

    public static string[] Lookup(string source, int offset)
    {
        var (compilation, tree, position) = EditorContext(source, offset);
        var model = compilation.GetSemanticModel(tree);
        var token = tree.GetRoot().FindToken(position - 1);
        INamespaceOrTypeSymbol? container = null;
        if (token.Parent?.FirstAncestorOrSelf<MemberAccessExpressionSyntax>() is { } member)
        {
            container = model.GetTypeInfo(member.Expression).Type;
        }
        return model.LookupSymbols(position, container)
            .Where(static symbol => symbol.CanBeReferencedByName && symbol.Kind is SymbolKind.Method or SymbolKind.Local or
                SymbolKind.Field or SymbolKind.Parameter or SymbolKind.Property or SymbolKind.NamedType)
            .Select(static symbol => symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))
            .Distinct(StringComparer.Ordinal).ToArray();
    }

    public static ShaderCompilation Compile(string text, CancellationToken cancellation = default)
    {
        var original = SourceText.From(text);
        var mapping = new List<(int Start, int End, int Original)>();
        var body = new StringBuilder();
        ShaderProblem Problem(string id, string message, int start, int length)
        {
            start = Math.Clamp(start, 0, text.Length);
            var position = original.Lines.GetLinePosition(start);
            return new(id, message, start, Math.Min(length, text.Length - start), position.Line + 1, position.Character + 1);
        }
        ShaderProblem Mapped(string id, string message, int start, int length)
        {
            foreach (var range in mapping)
            {
                if (start >= range.Start && start <= range.End)
                {
                    return Problem(id, message, range.Original + start - range.Start, length);
                }
            }
            return Problem(id, message, text.Length, 0);
        }
        void AppendSource(int start, int end)
        {
            mapping.Add((body.Length, body.Length + end - start, start));
            body.Append(text, start, end - start).AppendLine();
        }

        const string shell = "class Document {\n";
        var parsed = CSharpSyntaxTree.ParseText(shell + text + "\n}", cancellationToken: cancellation);
        var document = parsed.GetCompilationUnitRoot(cancellation).Members.OfType<ClassDeclarationSyntax>().First();
        var methods = document.Members.OfType<MethodDeclarationSyntax>().ToArray();
        if (!methods.Any(static m => m.Identifier.ValueText == "Image") && !document.ContainsDiagnostics)
        {
            return ShaderCompilation.Failure(Problem("TOY003", "Define the image pass: static Float4 Image(Float2 uv) { return new Float4(uv, 0f, 1f); }", text.Length, 0));
        }
        string[] passes = Passes.Where(pass => pass == "Image" || methods.Any(m => m.Identifier.ValueText == pass)).ToArray();
        body.AppendLine(Prefix);
        // Explicit IDs keep the fixed live contract identical on WASM, where the generator's
        // legacy asset-ID derivation algorithm is unavailable.
        foreach (string pass in passes)
        {
            string id = $"734bf080-3227-4f86-b8d8-2b561c42001{Array.IndexOf(Passes, pass)}";
            body.AppendLine($"[ShaderProgram(\"{pass}\", ShaderProgramKind.Graphics, nameof(MainVS), nameof({pass}PS), AssetId = \"{id}\")]");
        }
        body.AppendLine(Uniforms);
        int cursor = 0;
        int fieldCount = 0;
        var globals = new List<(int Start, int End)>();
        foreach (var field in document.Members.TakeWhile(static item => item is FieldDeclarationSyntax).Cast<FieldDeclarationSyntax>())
        {
            int end = Math.Min(text.Length, field.Span.End - shell.Length);
            if (field.Modifiers.Any(SyntaxKind.ConstKeyword) ||
                (field.Modifiers.Any(SyntaxKind.StaticKeyword) && field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)))
            {
                globals.Add((cursor, end));
                cursor = end;
                continue;
            }
            int width = field.Declaration.Type.ToString() switch { "float" => 1, "Float2" => 2, "Float4" => 4, _ => 0 };
            if (width == 0 || field.Declaration.Variables.Count != 1 || !field.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                field.Modifiers.Count != 1 || field.Declaration.Variables[0].Initializer is not null || fieldCount >= 11)
            {
                return ShaderCompilation.Failure(Problem("TOY001", "Use up to 11 public float, Float2 or Float4 parameter fields.",
                    field.SpanStart - shell.Length, field.Span.Length));
            }
            AppendSource(cursor, end);
            cursor = end;
            for (int i = width; i < 4; i++)
            {
                body.AppendLine($"public float pad{fieldCount}_{i};");
            }
            fieldCount++;
        }
        body.AppendLine(Resources);
        foreach (var global in globals)
        {
            AppendSource(global.Start, global.End);
        }
        AppendSource(cursor, text.Length);
        foreach (string pass in passes)
        {
            body.AppendLine($"[ShaderAssetId(\"734bf080-3227-4f86-b8d8-2b561c42002{Array.IndexOf(Passes, pass)}\")]");
            body.AppendLine($"[ShaderEntry(ShaderStageKind.Pixel)] [return: SvTarget] static Float4 {pass}PS(Vertex v) {{ return {pass}(v.Uv); }}");
        }
        body.AppendLine("}");
        var tree = CSharpSyntaxTree.ParseText(body.ToString(), path: "Shader.cs", cancellationToken: cancellation);
        var compilation = Template.Value.AddSyntaxTrees(tree);
        string DiagnosticMessage(Diagnostic diagnostic)
        {
            string message = diagnostic.GetMessage();
            if (diagnostic.Id != "CS0103")
            {
                return message;
            }
            string? suggestion = tree.GetText(cancellation).ToString(diagnostic.Location.SourceSpan) switch
            {
                "fract" or "Fract" => "Frac",
                "mix" => "Lerp",
                "mod" => "Mod",
                "dFdx" or "DDX" => "Ddx",
                "dFdy" or "DDY" => "Ddy",
                "smoothstep" or "SmoothStep" => "Smoothstep",
                "fwidth" or "FWidth" => "Fwidth",
                _ => null
            };
            return suggestion is null ? message : $"{message}. Did you mean {suggestion}?";
        }
        var errors = compilation.GetDiagnostics(cancellation).Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => Mapped(d.Id, DiagnosticMessage(d), d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)).ToArray();
        if (errors.Length != 0)
        {
            return ShaderCompilation.Failure(errors);
        }
        var type = compilation.GetTypeByMetadataName("Live") ?? throw new InvalidOperationException("Missing shader declaration.");
        var parameters = new List<ShaderParameter>();
        foreach (var field in type.GetTypeMembers("Uniforms").Single().GetMembers().OfType<IFieldSymbol>().Skip(12))
        {
            if (field.Name.StartsWith("pad", StringComparison.Ordinal) && field.GetAttributes().Length == 0)
            {
                continue;
            }
            var parameter = ReadParameter(field, BuiltinBytes + parameters.Count * 16);
            if (parameter is null)
            {
                var span = field.Locations[0].SourceSpan;
                return ShaderCompilation.Failure(Mapped("TOY002", "Invalid slider, colour, toggle or point declaration.", span.Start, span.Length));
            }
            parameters.Add(parameter);
        }
        var result = ShaderTranslator.Translate(type, type.GetAttributes()[0], compilation, cancellation);
        var diagnostics = result.Diagnostics.Where(static d => d.Id != "AIBOU097")
            .Select(d => Mapped(d.Id, d.Message, d.SpanStart, d.SpanLength)).ToArray();
        if (diagnostics.Length != 0 || result.Hlsl is null || result.Wgsl is null || !result.CanEmit)
        {
            return ShaderCompilation.Failure(diagnostics.Length != 0 ? diagnostics :
                [Problem("TOY003", "Both HLSL and WGSL are required.", 0, text.Length)]);
        }
        var entries = result.Entries.Select(entry =>
        {
            string Source(ShaderLanguage language) => result.EntryArtifacts
                .Single(a => a.EntryId == entry.AssetId && a.Language == (int)language).Source;
            return new ShaderEntry(entry.Name, Source(ShaderLanguage.Hlsl), Source(ShaderLanguage.Wgsl));
        }).ToArray();
        return new(result.Hlsl, result.Wgsl, result.ContractJson, entries, [.. parameters], []);
    }

    private static ShaderParameter? ReadParameter(IFieldSymbol field, int offset)
    {
        ImmutableArray<AttributeData> attributes = field.GetAttributes();
        if (attributes.Length != 1)
        {
            return null;
        }
        var attribute = attributes[0];
        var values = attribute.ConstructorArguments.Select(static a => Convert.ToSingle(a.Value,
            System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (!values.All(float.IsFinite))
        {
            return null;
        }
        return (attribute.AttributeClass?.Name, field.Type.Name) switch
        {
            ("SliderAttribute", "Single") when values[0] < values[1] && values[2] >= values[0] && values[2] <= values[1] =>
                new(field.Name, ParameterKind.Slider, offset, values[0], values[1], [values[2]]),
            ("ToggleAttribute", "Single") => new(field.Name, ParameterKind.Toggle, offset, 0, 1, values),
            ("ColourAttribute", "Float4") when values.All(static v => v is >= 0 and <= 1) =>
                new(field.Name, ParameterKind.Colour, offset, 0, 1, values),
            ("PointAttribute", "Float2") when values.All(static v => v is >= 0 and <= 1) =>
                new(field.Name, ParameterKind.Point, offset, 0, 1, values),
            _ => null
        };
    }
}
