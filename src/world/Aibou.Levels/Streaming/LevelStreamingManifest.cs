using System.Text.Json;

namespace Aibou.Levels.Streaming;

/// <summary>
/// Describes the spatial cell layout and hysteresis load/unload radii for a streamable world (<c>.aiboustrm.json</c>).
/// </summary>
public sealed class LevelStreamingManifest
{
    /// <summary>
    /// The canonical file extension for diffable JSON streaming manifests.
    /// </summary>
    public const string ManifestExtension = ".aiboustrm.json";

    /// <summary>
    /// Gets or sets the nominal edge length of each square streaming cell in meters.
    /// </summary>
    public float CellSize { get; set; } = 256f;

    /// <summary>
    /// Gets or sets the radial distance in meters within which unloaded cells begin loading.
    /// </summary>
    public float LoadRadius { get; set; } = 512f;

    /// <summary>
    /// Gets or sets the radial distance in meters beyond which loaded cells are unloaded.
    /// Must be greater than or equal to <see cref="LoadRadius"/> to provide hysteresis.
    /// </summary>
    public float UnloadRadius { get; set; } = 640f;

    /// <summary>
    /// Gets or sets the list of streamable cells managed by this manifest.
    /// </summary>
    public LevelCellDescriptor[] Cells { get; set; } = [];

    /// <summary>
    /// Serializes <paramref name="manifest"/> into the canonical diffable JSON format (<c>.aiboustrm.json</c>).
    /// </summary>
    /// <param name="manifest">The streaming manifest to serialize.</param>
    /// <returns>The indented JSON representation of <paramref name="manifest"/>.</returns>
    public static string SerializeJson(LevelStreamingManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, LevelJsonContext.Default.LevelStreamingManifest);
    }

    /// <summary>
    /// Serializes <paramref name="manifest"/> into UTF-8 bytes of the canonical diffable JSON format (<c>.aiboustrm.json</c>).
    /// </summary>
    /// <param name="manifest">The streaming manifest to serialize.</param>
    /// <returns>The UTF-8 encoded indented JSON bytes.</returns>
    public static byte[] SerializeJsonUtf8(LevelStreamingManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(manifest, LevelJsonContext.Default.LevelStreamingManifest);
    }

    /// <summary>
    /// Deserializes a <see cref="LevelStreamingManifest"/> from diffable JSON text (<c>.aiboustrm.json</c>).
    /// </summary>
    /// <param name="json">The JSON manifest text.</param>
    /// <returns>The deserialized streaming manifest.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static LevelStreamingManifest DeserializeJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Level streaming manifest JSON payload is empty.");
        }

        try
        {
            LevelStreamingManifest? manifest = JsonSerializer.Deserialize(json, LevelJsonContext.Default.LevelStreamingManifest);
            return manifest ?? throw new InvalidDataException("Level streaming manifest JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Level streaming manifest JSON payload is not valid JSON.", ex);
        }
    }

    /// <summary>
    /// Deserializes a <see cref="LevelStreamingManifest"/> from UTF-8 JSON bytes (<c>.aiboustrm.json</c>).
    /// </summary>
    /// <param name="utf8Json">The UTF-8 JSON bytes.</param>
    /// <returns>The deserialized streaming manifest.</returns>
    /// <exception cref="InvalidDataException">The JSON is empty, malformed, or deserializes to <see langword="null"/>.</exception>
    public static LevelStreamingManifest DeserializeJson(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
        {
            throw new InvalidDataException("Level streaming manifest JSON payload is empty.");
        }

        if (utf8Json.Length >= 3 && utf8Json[0] == 0xEF && utf8Json[1] == 0xBB && utf8Json[2] == 0xBF)
        {
            utf8Json = utf8Json.Slice(3);
        }

        try
        {
            LevelStreamingManifest? manifest = JsonSerializer.Deserialize(utf8Json, LevelJsonContext.Default.LevelStreamingManifest);
            return manifest ?? throw new InvalidDataException("Level streaming manifest JSON payload deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Level streaming manifest JSON payload is not valid JSON.", ex);
        }
    }
}
