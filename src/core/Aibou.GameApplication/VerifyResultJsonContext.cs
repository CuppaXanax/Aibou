using System.Text.Json.Serialization;

namespace Aibou.GameApplication;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VerifyResult))]
internal sealed partial class VerifyResultJsonContext : JsonSerializerContext
{
}
