using System.Text.Json.Serialization;

namespace Aibou.Cinematics.Animation;

[JsonSourceGenerationOptions(WriteIndented = true, MaxDepth = 600)]
[JsonSerializable(typeof(SequenceJsonSerializer.Document))]
internal sealed partial class SequenceJsonContext : JsonSerializerContext
{
}
