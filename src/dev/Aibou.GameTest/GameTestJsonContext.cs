using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.GameTest;

/// <summary>
/// Provides Native AOT-compatible, reflection-free source-generated JSON serialization metadata for <see cref="GameTestReplayArtifact"/> files.
/// </summary>
[SuppressMessage("ApiDesign", "RS0041:Public members should not use oblivious types", Justification = "System.Text.Json source generator emits oblivious JsonTypeInfo<T> properties.")]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(GameTestReplayArtifact))]
[JsonSerializable(typeof(GameTestTimelineEvent))]
[JsonSerializable(typeof(GameTestInputRecord))]
[JsonSerializable(typeof(GameTestEntitySnapshot))]
public sealed partial class GameTestJsonContext : JsonSerializerContext;
