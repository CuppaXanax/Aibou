using System.Text.Json;

namespace Aibou.GameTest;

/// <summary>
/// Serializes and deserializes <see cref="GameTestReplayArtifact"/> documents (<c>.aiboureplay.json</c>) using reflection-free source-generated JSON metadata.
/// </summary>
public static class GameTestReplaySerializer
{
    /// <summary>
    /// The canonical file extension for serialized Aibou game test replay artifacts.
    /// </summary>
    public const string FileExtension = ".aiboureplay.json";

    /// <summary>
    /// Serializes <paramref name="artifact"/> into an indented JSON string.
    /// </summary>
    /// <param name="artifact">The replay artifact to serialize.</param>
    /// <returns>The JSON text representation.</returns>
    public static string Serialize(GameTestReplayArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return JsonSerializer.Serialize(artifact, GameTestJsonContext.Default.GameTestReplayArtifact);
    }

    /// <summary>
    /// Serializes <paramref name="artifact"/> into UTF-8 encoded JSON bytes.
    /// </summary>
    /// <param name="artifact">The replay artifact to serialize.</param>
    /// <returns>The UTF-8 JSON bytes.</returns>
    public static byte[] SerializeUtf8(GameTestReplayArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return JsonSerializer.SerializeToUtf8Bytes(artifact, GameTestJsonContext.Default.GameTestReplayArtifact);
    }

    /// <summary>
    /// Deserializes a <see cref="GameTestReplayArtifact"/> from JSON text.
    /// </summary>
    /// <param name="json">The JSON replay text.</param>
    /// <returns>The deserialized replay artifact.</returns>
    /// <exception cref="InvalidDataException">The JSON text is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static GameTestReplayArtifact Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Game test replay JSON payload is empty.");
        }

        try
        {
            GameTestReplayArtifact? artifact = JsonSerializer.Deserialize(json, GameTestJsonContext.Default.GameTestReplayArtifact);
            return artifact ?? throw new InvalidDataException("Game test replay JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Game test replay JSON payload is not valid JSON.", ex);
        }
    }

    /// <summary>
    /// Deserializes a <see cref="GameTestReplayArtifact"/> from UTF-8 JSON bytes.
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON bytes.</param>
    /// <returns>The deserialized replay artifact.</returns>
    /// <exception cref="InvalidDataException">The UTF-8 JSON payload is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static GameTestReplayArtifact Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            throw new InvalidDataException("Game test replay JSON payload is empty.");
        }

        try
        {
            GameTestReplayArtifact? artifact = JsonSerializer.Deserialize(utf8Json, GameTestJsonContext.Default.GameTestReplayArtifact);
            return artifact ?? throw new InvalidDataException("Game test replay JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Game test replay JSON payload is not valid JSON.", ex);
        }
    }

    /// <summary>
    /// Writes <paramref name="artifact"/> to <paramref name="filePath"/> as UTF-8 JSON, creating parent directories if needed.
    /// </summary>
    /// <param name="artifact">The replay artifact to persist.</param>
    /// <param name="filePath">The destination file path.</param>
    public static void WriteToFile(GameTestReplayArtifact artifact, string filePath)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(filePath, SerializeUtf8(artifact));
    }

    /// <summary>
    /// Reads and deserializes a <see cref="GameTestReplayArtifact"/> from <paramref name="filePath"/>.
    /// </summary>
    /// <param name="filePath">The source file path.</param>
    /// <returns>The deserialized replay artifact.</returns>
    public static GameTestReplayArtifact ReadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        byte[] bytes = File.ReadAllBytes(filePath);
        return Deserialize(bytes);
    }
}
