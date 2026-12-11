using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>
/// Provides AOT-compatible, reflection-free source-generated JSON serialization metadata for <see cref="MaterialAssetDto"/>.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MaterialAssetDto))]
public sealed partial class MaterialJsonContext : JsonSerializerContext;
