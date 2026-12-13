using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Input;

/// <summary>
/// Provides Native AOT-compatible, reflection-free source-generated JSON serialization metadata for input binding profiles.
/// </summary>
[SuppressMessage("ApiDesign", "RS0041:Public members should not use oblivious types", Justification = "System.Text.Json source generator emits oblivious JsonTypeInfo<T> properties.")]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(InputProfileDocument))]
[JsonSerializable(typeof(InputBindingRecord))]
public sealed partial class InputJsonContext : JsonSerializerContext;
