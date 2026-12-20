using System.Text.Json.Serialization;

namespace Aibou.Networking;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SignalingWireEnvelope))]
internal sealed partial class SignalingJsonContext : JsonSerializerContext;
