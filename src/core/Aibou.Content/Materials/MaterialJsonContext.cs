using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>
/// Provides AOT-compatible, reflection-free source-generated JSON serialization metadata for <see cref="MaterialAssetDto"/>.
/// </summary>
[SuppressMessage("ApiDesign", "RS0041:Public members should not use oblivious types", Justification = "System.Text.Json source generator emits oblivious JsonTypeInfo<T> properties.")]
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MaterialAssetDto))]
public sealed partial class MaterialJsonContext : JsonSerializerContext;
