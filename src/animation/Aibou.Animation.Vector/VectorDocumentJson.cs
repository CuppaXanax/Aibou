using System.Text.Json.Serialization;

namespace Aibou.Animation.Vector;

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(VectorDocument))]
internal sealed partial class VectorDocumentJson : JsonSerializerContext;
