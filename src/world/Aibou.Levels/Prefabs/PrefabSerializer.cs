using System.Text.Json;
using MemoryPack;

namespace Aibou.Levels.Prefabs;

/// <summary>
/// Provides Native AOT-compatible JSON (<c>.aibouprefab.json</c>) and binary MemoryPack (<c>.aibouprefab</c>) serialization for <see cref="PrefabDocument"/>.
/// </summary>
public static class PrefabSerializer
{
    /// <summary>
    /// Serializes <paramref name="document"/> into the compact binary MemoryPack <c>.aibouprefab</c> format.
    /// </summary>
    /// <param name="document">The prefab document to serialize.</param>
    /// <returns>The serialized binary MemoryPack bytes.</returns>
    public static byte[] Serialize(PrefabDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return MemoryPackSerializer.Serialize(document);
    }

    /// <summary>
    /// Deserializes a <see cref="PrefabDocument"/> from either cooked binary MemoryPack (<c>.aibouprefab</c>) or diffable UTF-8 JSON (<c>.aibouprefab.json</c>) bytes.
    /// </summary>
    /// <param name="data">The serialized prefab document bytes.</param>
    /// <returns>The deserialized prefab document.</returns>
    /// <exception cref="InvalidDataException">The payload is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static PrefabDocument Deserialize(ReadOnlySpan<byte> data) => DeserializeCore(data, uri: null);

    /// <summary>
    /// Serializes <paramref name="document"/> into the canonical diffable JSON authoring format (<c>.aibouprefab.json</c>).
    /// </summary>
    /// <param name="document">The prefab document to serialize.</param>
    /// <returns>The indented JSON representation of <paramref name="document"/>.</returns>
    public static string SerializeJson(PrefabDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, LevelJsonContext.Default.PrefabDocument);
    }

    /// <summary>
    /// Serializes <paramref name="document"/> into UTF-8 bytes of the canonical diffable JSON authoring format (<c>.aibouprefab.json</c>).
    /// </summary>
    /// <param name="document">The prefab document to serialize.</param>
    /// <returns>The UTF-8 encoded indented JSON bytes.</returns>
    public static byte[] SerializeJsonUtf8(PrefabDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.SerializeToUtf8Bytes(document, LevelJsonContext.Default.PrefabDocument);
    }

    /// <summary>
    /// Deserializes a <see cref="PrefabDocument"/> from diffable JSON authoring text (<c>.aibouprefab.json</c>).
    /// </summary>
    /// <param name="json">The JSON prefab document text.</param>
    /// <returns>The deserialized prefab document.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static PrefabDocument DeserializeJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Prefab JSON payload is empty.");
        }

        try
        {
            PrefabDocument? document = JsonSerializer.Deserialize(json, LevelJsonContext.Default.PrefabDocument);
            return document ?? throw new InvalidDataException("Prefab JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Prefab JSON payload is not a valid JSON prefab document.", ex);
        }
    }

    /// <summary>
    /// Deserializes a <see cref="PrefabDocument"/> from UTF-8 bytes of the diffable JSON authoring format (<c>.aibouprefab.json</c>).
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON bytes.</param>
    /// <returns>The deserialized prefab document.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static PrefabDocument DeserializeJson(ReadOnlySpan<byte> utf8Json) => DeserializeJsonCore(utf8Json, uri: null);

    internal static PrefabDocument DeserializeCore(ReadOnlySpan<byte> data, string? uri)
    {
        string source = uri is null ? "Prefab payload" : $"Prefab document '{uri}'";
        if (data.IsEmpty)
        {
            throw new InvalidDataException($"{source} is empty.");
        }

        if ((uri is not null && uri.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) || LevelLoader.LooksLikeJsonObject(data))
        {
            return DeserializeJsonCore(data, uri);
        }

        PrefabDocument? document;
        try
        {
            document = MemoryPackSerializer.Deserialize<PrefabDocument>(data);
        }
        catch (MemoryPackSerializationException ex)
        {
            throw new InvalidDataException($"{source} is not a valid MemoryPack prefab document.", ex);
        }

        return document ?? throw new InvalidDataException($"{source} deserialized to null.");
    }

    private static PrefabDocument DeserializeJsonCore(ReadOnlySpan<byte> utf8Json, string? uri)
    {
        string source = uri is null ? "Prefab JSON payload" : $"Prefab JSON document '{uri}'";
        if (utf8Json.IsEmpty)
        {
            throw new InvalidDataException($"{source} is empty.");
        }

        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
        {
            utf8Json = utf8Json.Slice(3);
        }

        try
        {
            PrefabDocument? document = JsonSerializer.Deserialize(utf8Json, LevelJsonContext.Default.PrefabDocument);
            return document ?? throw new InvalidDataException($"{source} deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{source} is not a valid JSON prefab document.", ex);
        }
    }
}
