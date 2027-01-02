using Aibou.ShaderToy.Compiler;
using Xunit;

namespace Aibou.ShaderToy.Tests;

public class CompilerTests
{
    [Fact]
    public void TemplateDocumentsCompileAndSourceFilesAreSelfContainedOnSave()
    {
        var assembly = typeof(CompilerTests).Assembly;
        var templates = assembly.GetManifestResourceNames().Where(static r => r.EndsWith(".aiboushader", StringComparison.Ordinal));
        Assert.NotEmpty(templates);
        foreach (string resource in templates)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var template = ShaderDocument.Load(reader.ReadToEnd());
            Assert.Empty(ShaderCompilerService.Compile(template.Source).Problems);
        }
        var fromFile = ShaderDocument.Load("""{"SourceFile":"Study.cs","Title":"Study"}""", static _ => "source");
        Assert.Equal("source", ShaderDocument.Load(fromFile.Save()).Source);
        Assert.Throws<InvalidDataException>(() => ShaderDocument.Load("""{"SourceFile":"../Study.cs"}""", static _ => ""));
    }

    [Theory]
    [InlineData("fract", "Frac")]
    [InlineData("mix", "Lerp")]
    [InlineData("mod", "Mod")]
    [InlineData("dFdx", "Ddx")]
    public void GlslNamesSuggestPortableEquivalent(string name, string equivalent)
    {
        string text = $"static Float4 Image(Float2 uv) {{ return {name}(uv); }}";
        var problem = Assert.Single(ShaderCompilerService.Compile(text).Problems);
        Assert.Equal(name, text.Substring(problem.Start, problem.Length));
        Assert.Contains("Did you mean " + equivalent, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SemanticLookupIncludesUniformsAndParameters()
    {
        const string source = "[Toggle(true)] public float Glow;\nstatic Float4 Image(Float2 uv) { return U.; }";
        var symbols = ShaderCompilerService.Lookup(source, source.IndexOf("U.", StringComparison.Ordinal) + 2);
        Assert.Contains(symbols, static s => s.EndsWith("Glow", StringComparison.Ordinal));
        Assert.Contains(symbols, static s => s.EndsWith("Time", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("static float Helper() => 1;")]
    public void MissingImageExplainsRequiredSignature(string code)
    {
        Assert.Contains("static Float4 Image(Float2 uv)", Assert.Single(ShaderCompilerService.Compile(code).Problems).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PortableMathConstantsAndStackArraysTranslate()
    {
        var result = ShaderCompilerService.Compile("""
            const float Scale = 2f;
            [Toggle(true)] public float Active;
            static readonly Float2 Offset = new Float2(0.5f, 0.5f);
            static Float4 Image(Float2 uv)
            {
                Span<float> weights = stackalloc float[] { Scale, 1f };
                float[] factors = new float[2];
                factors[0] = weights[0];
                Float2 p = Mul(new Float2x2(0f, -1f, 1f, 0f), uv - Offset);
                Float2 q = Refract(p, new Float2(0f, 1f), 0.7f);
                float v = Smoothstep(0f, 1f, Frac(Mod(p.x, factors[0])));
                return new Float4(q + Ddx(p) + Ddy(p), Fwidth(v), U.Active);
            }
            """);
        Assert.Empty(result.Problems);
        var image = result.Entries.Single(static e => e.Name == "ImagePS");
        Assert.Contains("float2x2", image.Hlsl, StringComparison.Ordinal);
        Assert.Contains("mat2x2", image.Wgsl, StringComparison.Ordinal);
        Assert.Contains("refract(p, vec2<f32>(0.0, 1.0), 0.7", image.Wgsl, StringComparison.Ordinal);
        Assert.Contains("dpdx", image.Wgsl, StringComparison.Ordinal);
        Assert.Contains("ddx", image.Hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentRoundTripsEditorLineEndingsAndChangedValues()
    {
        var source = new ShaderDocument("// 気\r\nstatic Float4 Image(Float2 uv) { return U.Tint; }\r\n",
            new() { ["Tint"] = [0.25f, 0.5f, 0.75f, 1] });
        var restored = ShaderDocument.Load(source.Save());
        Assert.Equal(source.Source, restored.Source);
        Assert.Equal(source.Values["Tint"], restored.Values["Tint"]);
        Assert.Throws<InvalidDataException>(() => ShaderDocument.Load("""{"Source":"", "Values":{"Tint":[1,2,3]}}"""));
    }

    [Fact]
    public void AuroraHasStableParameterRowsAndPortableEntryPoints()
    {
        using var reader = new StreamReader(typeof(CompilerTests).Assembly.GetManifestResourceStream("Aurora.cs")!);
        var result = ShaderCompilerService.Compile(reader.ReadToEnd());
        Assert.Empty(result.Problems);
        Assert.Equal([80, 96, 112, 128], result.Parameters.Select(static p => p.ByteOffset));
        Assert.Equal([1f], result.Parameters[^1].Initial);
        Assert.All(result.Entries, entry =>
        {
            Assert.Contains(entry.Name, entry.Hlsl, StringComparison.Ordinal);
            Assert.Contains(entry.Name, entry.Wgsl, StringComparison.Ordinal);
        });
        Assert.NotNull(result.ReadContract());
    }

    [Fact]
    public void CompilerMapsBothParameterAndBodySpansToTheOriginalDocument()
    {
        const string code = "[Toggle(true)] public float Glow;\r\nstatic Float4 Image(Float2 uv) { return unknown; }";
        var error = Assert.Single(ShaderCompilerService.Compile(code).Problems);
        Assert.Equal(2, error.Line);
        Assert.Equal("unknown", code.Substring(error.Start, error.Length));
        const string invalid = "[Slider(1,0,0)] public float Gain;\nstatic Float4 Image(Float2 uv) { return default; }";
        error = Assert.Single(ShaderCompilerService.Compile(invalid).Problems);
        Assert.Equal("Gain", invalid.Substring(error.Start, error.Length));
    }

    [Fact]
    public void FourFeedbackBuffersAndTextureInputsTranslateTogether()
    {
        var result = ShaderCompilerService.Compile("""
            static Float4 BufferA(Float2 uv) { return A.SampleLevel(Linear, uv, 0f) + Noise.SampleLevel(Linear, uv, 0f); }
            static Float4 BufferB(Float2 uv) { return A.SampleLevel(Linear, uv, 0f); }
            static Float4 BufferC(Float2 uv) { return B.SampleLevel(Linear, uv, 0f); }
            static Float4 BufferD(Float2 uv) { return C.SampleLevel(Linear, uv, 0f); }
            static Float4 Image(Float2 uv) { return D.SampleLevel(Linear, uv, 0f) * Picture.SampleLevel(Linear, uv, 0f); }
            """);
        Assert.Empty(result.Problems);
        Assert.Equal(6, result.Entries.Length);
    }

    [Fact]
    public async Task LateResultsAreDiscardedAndOnlyNewestPendingEditStarts()
    {
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> started = [], published = [], discarded = [];
        await using var queue = new EditQueue<string>((source, _) =>
        {
            started.Add(source);
            return source == "first" ? first.Task : Task.FromResult(source);
        }, published.Add, error => throw error, TimeSpan.Zero, discarded.Add);
        queue.Submit("first");
        queue.Submit("middle");
        queue.Submit("latest");
        first.SetResult("first");
        await queue.Completion;
        Assert.Equal(["first", "latest"], started);
        Assert.Equal(["latest"], published);
        Assert.Equal(["first"], discarded);
    }
}
