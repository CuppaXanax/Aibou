using System.Text.Json.Serialization;
using System.Text.Json;
using Aibou.Shaders.Contracts;

namespace Aibou.ShaderToy.Compiler;

public sealed record ShaderProblem(string Id, string Message, int Start, int Length, int Line, int Column);
public sealed record ShaderEntry(string Name, string Hlsl, string Wgsl);
public enum ParameterKind { Slider, Colour, Toggle, Point }
public sealed record ShaderParameter(string Name, ParameterKind Kind, int ByteOffset, float Minimum, float Maximum, float[] Initial);
public sealed record ShaderCompilation(string Hlsl, string Wgsl, string ContractJson, ShaderEntry[] Entries,
    ShaderParameter[] Parameters, ShaderProblem[] Problems)
{
    [JsonIgnore]
    public bool Success => Problems.Length == 0;

    // Use the engine contract codec for resource groups, stage visibility and byte layouts.
    public ShaderContract ReadContract() => ShaderContractCodec.Deserialize(ContractJson);

    public static ShaderCompilation Failure(params ShaderProblem[] problems) => new("", "", "", [], [], problems);
}

[JsonSerializable(typeof(ShaderCompilation))]
[JsonSerializable(typeof(ShaderDocument))]
public partial class CompilationJson : JsonSerializerContext;

public sealed record ShaderDocument(string Source, Dictionary<string, float[]> Values)
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string[] Tags { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceFile { get; init; }
    public string Save() => JsonSerializer.Serialize(this, CompilationJson.Default.ShaderDocument);
    public static ShaderDocument Load(string text, Func<string, string>? sibling = null)
    {
        var document = JsonSerializer.Deserialize(text, CompilationJson.Default.ShaderDocument)
            ?? throw new InvalidDataException("Missing document.");
        if (document.SourceFile is { } file)
        {
            if (sibling is null || file.IndexOfAny(['/', '\\', ':']) >= 0 || !file.EndsWith(".cs", StringComparison.Ordinal))
            {
                throw new InvalidDataException("SourceFile must name a sibling .cs file in a showcase.");
            }
            document = document with { Source = sibling(file), SourceFile = null };
        }
        document = document with { Values = document.Values ?? [], Tags = document.Tags ?? [] };
        if (document.Source is null ||
            document.Values.Values.Any(static value => value is null || value.Length is not (1 or 2 or 4) ||
                !value.All(float.IsFinite)))
        {
            throw new InvalidDataException("Invalid shader source or parameter values.");
        }
        return document;
    }
}

public interface IShaderCompilerService
{
    Task<ShaderCompilation> CompileAsync(string text, CancellationToken cancellation);
}
