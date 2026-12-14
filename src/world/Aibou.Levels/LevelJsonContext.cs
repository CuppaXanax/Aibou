using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.Levels.Prefabs;
using Aibou.Levels.Streaming;

namespace Aibou.Levels;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    Converters = [typeof(Vector2JsonConverter), typeof(Vector3JsonConverter), typeof(QuaternionJsonConverter)])]
[JsonSerializable(typeof(LevelDocument))]
[JsonSerializable(typeof(PrefabDocument))]
[JsonSerializable(typeof(LevelStreamingManifest))]
internal sealed partial class LevelJsonContext : JsonSerializerContext
{
}
