using Aibou.ShaderToy.Compiler;
using Xunit;

namespace Aibou.ShaderToy.Tests;

public class CompilerTests
{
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
