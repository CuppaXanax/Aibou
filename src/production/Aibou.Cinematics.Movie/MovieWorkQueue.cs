using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Cinematics.Movie;

/// <summary>
/// Stores independently publishable frame tiles in a directory that can be shared by
/// multiple workers. A work item is complete only when its stored content validates.
/// </summary>
public sealed partial class MovieWorkQueue
{
    private const string ManifestFileName = "movie-work.json";
    private const int ManifestVersion = 1;
    private static ReadOnlySpan<byte> ItemMagic => "AIBOUWK1"u8;
    private const int ItemHeaderLength = 8 + 32 + (6 * sizeof(int)) + sizeof(long) + 32;

    private readonly string _directory;
    private readonly byte[] _jobIdentity;
    private readonly ReadOnlyCollection<MovieWorkItem> _items;

    /// <summary>
    /// Creates or resumes a queue for the specified movie job. Reusing a directory
    /// with a different job identity is rejected.
    /// </summary>
    /// <param name="directory">Directory used for the queue manifest and tile data.</param>
    /// <param name="fingerprint">Caller-provided identity for the source and render settings.</param>
    /// <param name="width">Full output width in pixels.</param>
    /// <param name="height">Full output height in pixels.</param>
    /// <param name="frameCount">Number of frames in the output.</param>
    /// <param name="tileSize">Maximum edge length of each square tile.</param>
    public MovieWorkQueue(string directory, string fingerprint, int width, int height, int frameCount, int tileSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);

        int tilesAcross = 1 + ((width - 1) / tileSize);
        int tilesDown = 1 + ((height - 1) / tileSize);
        int itemCount = checked(checked(tilesAcross * tilesDown) * frameCount);
        var items = new MovieWorkItem[itemCount];
        int index = 0;
        for (int frame = 0; frame < frameCount; frame++)
        {
            for (int tileY = 0; tileY < tilesDown; tileY++)
            {
                int y = checked(tileY * tileSize);
                int tileHeight = Math.Min(tileSize, height - y);
                for (int tileX = 0; tileX < tilesAcross; tileX++)
                {
                    int x = checked(tileX * tileSize);
                    int tileWidth = Math.Min(tileSize, width - x);
                    items[index] = new MovieWorkItem(frame, x, y, tileWidth, tileHeight, index);
                    index++;
                }
            }
        }

        var manifest = new QueueManifest(ManifestVersion, fingerprint, width, height, frameCount, tileSize);
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, QueueManifestJsonContext.Default.QueueManifest);
        _jobIdentity = SHA256.HashData(manifestBytes);
        _directory = Path.GetFullPath(directory);
        _items = Array.AsReadOnly(items);

        Directory.CreateDirectory(_directory);
        EnsureManifest(manifestBytes);
    }

    /// <summary>All work items in stable frame, row, then column order.</summary>
    public IReadOnlyList<MovieWorkItem> Items => _items;

    /// <summary>Returns whether the item has a complete, valid on-disk result.</summary>
    public bool IsComplete(MovieWorkItem item)
    {
        ValidateItem(item);
        string path = GetItemPath(item);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            ValidateStoredItem(path, item, readPayload: false);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Atomically publishes the bytes for an item, replacing missing or corrupt data.</summary>
    public void Publish(MovieWorkItem item, ReadOnlySpan<byte> data)
    {
        ValidateItem(item);
        string destination = GetItemPath(item);
        if (IsComplete(item))
        {
            return;
        }

        string temporaryPath = Path.Combine(_directory, $".{item.Index}.{Guid.NewGuid():N}.tmp");
        try
        {
            WriteItem(temporaryPath, item, data);
            try
            {
                File.Move(temporaryPath, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                if (IsComplete(item))
                {
                    return;
                }

                File.Move(temporaryPath, destination, overwrite: true);
            }
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    /// <summary>Reads and validates the published bytes for an item.</summary>
    public byte[] Read(MovieWorkItem item)
    {
        ValidateItem(item);
        return ValidateStoredItem(GetItemPath(item), item, readPayload: true)!;
    }

    private void EnsureManifest(byte[] expectedManifest)
    {
        string path = Path.Combine(_directory, ManifestFileName);
        if (File.Exists(path))
        {
            ValidateManifest(path, expectedManifest);
            return;
        }

        string temporaryPath = Path.Combine(_directory, $".{ManifestFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(expectedManifest);
                stream.Flush(flushToDisk: true);
            }

            try
            {
                File.Move(temporaryPath, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                ValidateManifest(path, expectedManifest);
            }
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private static void ValidateManifest(string path, byte[] expectedManifest)
    {
        byte[] actual = File.ReadAllBytes(path);
        QueueManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(actual, QueueManifestJsonContext.Default.QueueManifest);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The movie work queue manifest is corrupt.", exception);
        }

        if (manifest is null || !actual.AsSpan().SequenceEqual(expectedManifest))
        {
            throw new InvalidOperationException("The movie work directory belongs to a different or incompatible job.");
        }
    }

    private void WriteItem(string path, MovieWorkItem item, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[ItemHeaderLength];
        ItemMagic.CopyTo(header);
        _jobIdentity.CopyTo(header[8..40]);
        int offset = 40;
        WriteInt(header, ref offset, item.Index);
        WriteInt(header, ref offset, item.Frame);
        WriteInt(header, ref offset, item.X);
        WriteInt(header, ref offset, item.Y);
        WriteInt(header, ref offset, item.Width);
        WriteInt(header, ref offset, item.Height);
        BinaryPrimitives.WriteInt64LittleEndian(header[offset..], data.Length);
        offset += sizeof(long);
        SHA256.HashData(data, header[offset..]);

        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(header);
        stream.Write(data);
        stream.Flush(flushToDisk: true);
    }

    private byte[]? ValidateStoredItem(string path, MovieWorkItem item, bool readPayload)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < ItemHeaderLength)
        {
            throw new InvalidDataException("The movie work item is truncated.");
        }

        Span<byte> header = stackalloc byte[ItemHeaderLength];
        stream.ReadExactly(header);
        if (!header[..8].SequenceEqual(ItemMagic) || !header[8..40].SequenceEqual(_jobIdentity))
        {
            throw new InvalidDataException("The movie work item has an invalid header or job identity.");
        }

        int offset = 40;
        bool itemMatches =
            ReadInt(header, ref offset) == item.Index &&
            ReadInt(header, ref offset) == item.Frame &&
            ReadInt(header, ref offset) == item.X &&
            ReadInt(header, ref offset) == item.Y &&
            ReadInt(header, ref offset) == item.Width &&
            ReadInt(header, ref offset) == item.Height;
        long payloadLength = BinaryPrimitives.ReadInt64LittleEndian(header[offset..]);
        offset += sizeof(long);
        ReadOnlySpan<byte> expectedHash = header[offset..(offset + 32)];

        if (!itemMatches || payloadLength < 0 || payloadLength != stream.Length - ItemHeaderLength)
        {
            throw new InvalidDataException("The movie work item metadata or payload length is invalid.");
        }

        if (!readPayload)
        {
            byte[] actualHash = SHA256.HashData(stream);
            if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            {
                throw new InvalidDataException("The movie work item content hash is invalid.");
            }

            return null;
        }

        if (payloadLength > int.MaxValue)
        {
            throw new InvalidDataException("The movie work item is too large to read.");
        }

        byte[] payload = new byte[(int)payloadLength];
        stream.ReadExactly(payload);
        byte[] payloadHash = SHA256.HashData(payload);
        if (!CryptographicOperations.FixedTimeEquals(payloadHash, expectedHash))
        {
            throw new InvalidDataException("The movie work item content hash is invalid.");
        }

        return payload;
    }

    private string GetItemPath(MovieWorkItem item) => Path.Combine(_directory, $"item_{item.Index:D10}.bin");

    private void ValidateItem(MovieWorkItem item)
    {
        if ((uint)item.Index >= (uint)_items.Count || _items[item.Index] != item)
        {
            throw new ArgumentException("The work item does not belong to this queue.", nameof(item));
        }
    }

    private static void WriteInt(Span<byte> destination, ref int offset, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], value);
        offset += sizeof(int);
    }

    private static int ReadInt(ReadOnlySpan<byte> source, ref int offset)
    {
        int value = BinaryPrimitives.ReadInt32LittleEndian(source[offset..]);
        offset += sizeof(int);
        return value;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A failed best-effort cleanup leaves only an unused staging file.
        }
        catch (UnauthorizedAccessException)
        {
            // A failed best-effort cleanup leaves only an unused staging file.
        }
    }

    private sealed record QueueManifest(int Version, string Fingerprint, int Width, int Height, int FrameCount, int TileSize);

    [JsonSerializable(typeof(QueueManifest))]
    private sealed partial class QueueManifestJsonContext : JsonSerializerContext
    {
    }
}
