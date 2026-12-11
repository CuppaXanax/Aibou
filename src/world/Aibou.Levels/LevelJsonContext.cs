using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Levels;

/// <summary>
/// Provides AOT-compatible, reflection-free source-generated JSON serialization metadata for <see cref="LevelDocument"/>.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true)]
[JsonSerializable(typeof(LevelDocument))]
public sealed partial class LevelJsonContext : JsonSerializerContext;
