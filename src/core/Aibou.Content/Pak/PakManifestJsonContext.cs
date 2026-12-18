using System.Text.Json.Serialization;

namespace Aibou.Content.Pak;

[JsonSerializable(typeof(PakContentManifest))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class PakManifestJsonContext : JsonSerializerContext;
