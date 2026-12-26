using System;
using System.IO;
using System.Linq;
using Aibou.Shaders.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MaterialGeneratorTests
{
    [Fact]
    public void WritesAlignedFieldsAcrossPartialDeclarationsAndImplementsSurface()
    {
        var (output, result) = Run(
            """
            namespace Demo;
            [AibouMaterial]
            public partial struct Paint
            {
                public Matrix4x4 Transform;
                public Texture2D Map;
                public MaterialSampler Sampler;
                public MaterialBuffer<int> Buffer;
                public Surface Evaluate(SurfaceInput input) => default;

                public static string Check()
                {
                    IMaterialSurface surface = new Paint { Weight = 2, @class = 6 };
                    var writer = new MaterialWriter();
                    surface.WriteParameters(writer);
                    return $"{GpuSizeInBytes}:{BufferOffset}:" + writer.Log;
                }
            }
            """,
            """
            namespace Demo;
            public partial struct Paint
            {
                public float Weight;
                private string Ignored;
                public static double Static;
                public int @class;
                public uint Count;
                public bool Active;
                public Vector2 UV;
                public Vector3 Normal;
                public Vector4 Color;
            }
            """);

        Assert.Empty(result.Diagnostics);
        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        SyntaxTree tree = Assert.Single(result.GeneratedSources).SyntaxTree;
        SemanticModel model = output.GetSemanticModel(tree);
        var writes = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => call.ArgumentList.Arguments)
            .Select(args => $"{model.GetSymbolInfo(args[2].Expression).Symbol!.Name}@{model.GetConstantValue(args[1].Expression).Value}");
        Assert.Equal("Weight@0;class@16;Count@32;Active@48;UV@64;Normal@80;Color@96;" +
            "Transform@112;Map@176;Sampler@192;Buffer@208", string.Join(";", writes));
    }

    [Fact]
    public void NonMatchingEvaluateOnlyImplementsParameters()
    {
        var (output, result) = Run("""
            public partial class Host
            {
                [AibouMaterial]
                public readonly partial struct Paint
                {
                    public readonly float Scale;
                    public static Surface Evaluate(SurfaceInput input) => default;
                    public Surface Evaluate(in SurfaceInput input) => default;
                }
            }
            """);
        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("IMaterialParameters", Assert.Single(output.GetTypeByMetadataName("Host+Paint")!.Interfaces).Name);
    }

    [Theory]
    [InlineData("[AibouMaterial] struct Paint { }", "AIBOU100")]
    [InlineData("[AibouMaterial] partial class Paint { }", "AIBOU100")]
    [InlineData("[AibouMaterial] partial struct Paint { public int GpuSizeInBytes; }", "AIBOU100")]
    [InlineData("[AibouMaterial] partial struct Paint { public double Value; }", "AIBOU101")]
    [InlineData("struct Texture2D { } [AibouMaterial] partial struct Paint { public Texture2D Map; }", "AIBOU101")]
    public void InvalidMaterialsReportErrorsWithoutPartialOutput(string source, string id)
    {
        var (_, result) = Run(source);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Empty(result.GeneratedSources);
    }

    private static (Compilation Output, GeneratorRunResult Result) Run(string source, string other = "")
    {
        const string contract = """
            global using System.Numerics;
            global using Aibou.Rendering.Authoring;
            namespace Aibou.Rendering.Authoring;
            public class AibouMaterialAttribute : System.Attribute { }
            public struct Surface { }
            public struct SurfaceInput { }
            public struct Texture2D { }
            public struct MaterialSampler { }
            public struct MaterialBuffer<T> { }
            public interface IMaterialParameters { void WriteParameters(MaterialWriter writer); }
            public interface IMaterialSurface : IMaterialParameters { Surface Evaluate(SurfaceInput input); }
            public class MaterialWriter
            {
                public string Log = "";
                public void Write<T>(string name, int offset, T value)
                {
                    Log += $"{name}@{offset}" + (value is float or int ? $"={value}" : "") + ";";
                }
            }
            """;
        var compilation = CSharpCompilation.Create("MaterialTest",
            [CSharpSyntaxTree.ParseText(contract), CSharpSyntaxTree.ParseText(source, path: "Z.cs"),
                CSharpSyntaxTree.ParseText(other, path: "A.cs")],
            [MetadataReference.CreateFromFile(((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator).First(path => Path.GetFileName(path) == "System.Private.CoreLib.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ShaderGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (output, driver.GetRunResult().Results.Single());
    }
}
