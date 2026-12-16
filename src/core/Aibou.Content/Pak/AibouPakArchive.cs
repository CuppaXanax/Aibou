using System.IO.Compression;
using System.Text;
using Aibou.Core.Diagnostics;

namespace Aibou.Content.Pak;

/// <summary>
/// Reads and writes indexed <c>.aiboupak</c> asset archives compressed with .NET 11's built-in Zstandard codec.
/// Stores a trailing table of contents for O(1) entry lookup and streaming extraction.
/// </summary>
[MustDispose]
public sealed class AibouPakArchive : IDisposable
{
    private const uint Magic = 0x4B415041; // "APAK"
    /// <summary>The constant format version value.</summary>
    public const ushort FormatVersion = 1;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly Dictionary<string, PakEntry> _entries;
    private readonly object _readGate = new();

    /// <summary>Gets the entry count.</summary>
    public int EntryCount => _entries.Count;
    /// <summary>Gets the paths.</summary>
    public IReadOnlyCollection<string> Paths => _entries.Keys;

    private AibouPakArchive(Stream stream, bool leaveOpen, Dictionary<string, PakEntry> entries)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        _entries = entries;
    }

    /// <summary>Writes an indexed <c>.aiboupak</c> archive to <paramref name="output"/> from the supplied path/data entries.</summary>
    /// <param name="output">Writable, seekable stream that receives the archive.</param>
    /// <param name="entries">Archive paths and uncompressed entry bytes.</param>
    /// <param name="compress">When <see langword="true"/>, compresses entries larger than 64 bytes when compression reduces their size.</param>
    public static void Create([Borrowed] Stream output, [Borrowed] IEnumerable<(string Path, byte[] Data)> entries, bool compress = true)
    {
        using var bw = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        bw.Write(Magic);
        bw.Write(FormatVersion);

        var toc = new List<PakEntry>();
        foreach (var (rawPath, data) in entries)
        {
            string normalized = NormalizePath(rawPath);
            long offset = output.Position;
            byte[] payload = data;
            bool isCompressed = false;

            if (compress && data.Length > 64)
            {
                using var ms = new MemoryStream();
                using (var zstd = new ZstandardStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zstd.Write(data, 0, data.Length);
                }
                if (ms.Length < data.Length)
                {
                    payload = ms.ToArray();
                    isCompressed = true;
                }
            }

            bw.Write(payload);
            toc.Add(new PakEntry(normalized, offset, payload.Length, data.Length, isCompressed));
        }

        long tocOffset = output.Position;
        bw.Write(toc.Count);
        foreach (var entry in toc)
        {
            bw.Write(entry.Path);
            bw.Write(entry.Offset);
            bw.Write(entry.CompressedSize);
            bw.Write(entry.UncompressedSize);
            bw.Write(entry.IsCompressed);
        }

        // Trailing footer: TOC offset (8 bytes) + Magic (4 bytes)
        bw.Write(tocOffset);
        bw.Write(Magic);
    }

    /// <summary>Opens the archive at <paramref name="filePath"/> for reading and owns the opened file stream.</summary>
    [return: Owned]
    public static AibouPakArchive OpenFile(string filePath)
    {
        var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Open(fs, leaveOpen: false);
    }

    /// <summary>Reads an archive index from <paramref name="stream"/>; the stream is disposed with the archive unless <paramref name="leaveOpen"/> is <see langword="true"/>.</summary>
    /// <exception cref="InvalidDataException">The stream is too small, has invalid header or footer data, or uses an unsupported format version.</exception>
    [return: Owned]
    public static AibouPakArchive Open(Stream stream, bool leaveOpen = false)
    {
        if (stream.Length < 18)
        {
            throw new InvalidDataException("Stream is too small to be a valid .aiboupak archive.");
        }

        using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        stream.Seek(0, SeekOrigin.Begin);
        if (br.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Invalid .aiboupak header magic.");
        }

        ushort version = br.ReadUInt16();
        if (version != FormatVersion)
        {
            throw new InvalidDataException($"Unsupported .aiboupak version {version}.");
        }

        stream.Seek(-12, SeekOrigin.End);
        long tocOffset = br.ReadInt64();
        if (br.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Invalid .aiboupak footer magic.");
        }

        stream.Seek(tocOffset, SeekOrigin.Begin);
        int count = br.ReadInt32();
        var entries = new Dictionary<string, PakEntry>(count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            string path = br.ReadString();
            long offset = br.ReadInt64();
            int compSize = br.ReadInt32();
            int uncompSize = br.ReadInt32();
            bool isComp = br.ReadBoolean();
            entries[path] = new PakEntry(path, offset, compSize, uncompSize, isComp);
        }

        return new AibouPakArchive(stream, leaveOpen, entries);
    }

    /// <summary>Reports whether the archive contains an entry with the specified path.</summary>
    public bool Contains(string path) => _entries.ContainsKey(NormalizePath(path));

    /// <summary>Attempts to get entry.</summary>
    public bool TryGetEntry(string path, out PakEntry entry) => _entries.TryGetValue(NormalizePath(path), out entry);

    /// <summary>Reads and, when needed, decompresses an entry into a new byte array.</summary>
    /// <exception cref="FileNotFoundException">No archive entry has the requested path.</exception>
    public byte[] ReadBytes(string path)
    {
        if (!TryGetEntry(path, out var entry))
        {
            throw new FileNotFoundException($"Asset '{path}' not found in .aiboupak archive.", path);
        }

        byte[] compressed = new byte[entry.CompressedSize];
        lock (_readGate)
        {
            _stream.Seek(entry.Offset, SeekOrigin.Begin);
            _stream.ReadExactly(compressed);
        }

        if (!entry.IsCompressed)
        {
            return compressed;
        }

        byte[] output = new byte[entry.UncompressedSize];
        using var src = new MemoryStream(compressed, writable: false);
        using var zstd = new ZstandardStream(src, CompressionMode.Decompress);
        zstd.ReadExactly(output);
        return output;
    }

    /// <summary>Opens a read-only stream for the specified archive entry.</summary>
    public Stream OpenReadStream(string path)
    {
        byte[] data = ReadBytes(path);
        return new MemoryStream(data, 0, data.Length, writable: false, publiclyVisible: true);
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/').TrimStart('/');

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }
}
