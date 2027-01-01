using System.Text.Json.Serialization;

namespace Aibou.GameApplication;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(SessionRequest))]
[JsonSerializable(typeof(SessionRecording))]
internal sealed partial class SessionJsonContext : JsonSerializerContext;
