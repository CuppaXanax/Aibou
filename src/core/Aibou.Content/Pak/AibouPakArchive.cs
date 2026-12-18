using System.Security.Cryptography;
using System.Text;
using Aibou.Core.Diagnostics;

namespace Aibou.Content.Pak;

/// <summary>Reads and writes indexed, aligned .aiboupak archives.</summary>
[MustDispose]
public sealed class AibouPakArchive : IDisposable
{
    private const uint Magic = 0x4B415041;
    private const byte MaximumAlignmentLog2 = 30;

    /// <summary>The constant format version value.</summary>
    public const ushort FormatVersion = 1;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly Dictionary<string, PakEntry> _entries;
    private readonly EntryReader _entryReader;
    private readonly PakCodecRegistry _codecs;

    /// <summary>Gets the entry count.</summary>
    public int EntryCount => _entries.Count;

    /// <summary>Gets the paths.</summary>
    public IReadOnlyCollection<string> Paths => _entries.Keys;

    private AibouPakArchive(Stream stream, bool leaveOpen, Dictionary<string, PakEntry> entries, PakCodecRegistry codecs)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        _entries = entries;
        _codecs = codecs;
        _entryReader = new EntryReader(stream);
    }

    /// <summary>Writes an indexed archive with Zstandard compression when it reduces entry size.</summary>
    public static void Create(
        [Borrowed] Stream output,
        [Borrowed] IEnumerable<(string Path, byte[] Data)> entries,
        bool compress = true,
        PakCodecRegistry? codecs = null)
    {
        Create(output, ToPayloads(entries), compress ? PakCodec.Zstandard : PakCodec.None, onlyWhenSmaller: true, codecs);
    }

    /// <summary>Writes an indexed archive using the requested per-entry codec.</summary>
    public static void Create(
        [Borrowed] Stream output,
        [Borrowed] IEnumerable<(string Path, byte[] Data)> entries,
        PakCodec codec,
        bool onlyWhenSmaller = false,
        PakCodecRegistry? codecs = null)
    {
        Create(output, ToPayloads(entries), codec, onlyWhenSmaller, codecs);
    }

    /// <summary>Writes an indexed archive with per-entry alignment and the requested codec.</summary>
    public static void Create(
        [Borrowed] Stream output,
        [Borrowed] IEnumerable<PakArchivePayload> entries,
        PakCodec codec,
        bool onlyWhenSmaller = false,
        PakCodecRegistry? codecs = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(entries);
        if (!output.CanWrite || !output.CanSeek)
        {
            throw new ArgumentException("The archive output must be writable and seekable.", nameof(output));
        }

        if (!Enum.IsDefined(codec))
        {
            throw new ArgumentOutOfRangeException(nameof(codec));
        }

        codecs ??= new PakCodecRegistry();
        IPakCodec? encoder = codec == PakCodec.None ? null : codecs.Get(codec);
        output.SetLength(0);
        output.Position = 0;
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);

        var toc = new List<PakEntry>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PakArchivePayload item in entries)
        {
            string rawPath = item.Path;
            byte[] data = item.Data;
            ArgumentNullException.ThrowIfNull(data);
            string path = NormalizePath(rawPath);
            if (path.Length == 0 || !paths.Add(path))
            {
                throw new InvalidDataException($"Archive path '{rawPath}' is empty or duplicated.");
            }

            byte alignmentLog2 = GetAlignmentLog2(item.Alignment);
            byte[] payload = data;
            PakCodec entryCodec = codec;
            if (codec != PakCodec.None && data.Length != 0)
            {
                byte[] candidate = encoder!.Encode(data);
                if (!onlyWhenSmaller || candidate.Length < data.Length)
                {
                    payload = candidate;
                }
                else
                {
                    entryCodec = PakCodec.None;
                }
            }

            Align(output, alignmentLog2);
            long offset = output.Position;
            writer.Write(payload);
            toc.Add(new PakEntry(
                path,
                offset,
                payload.Length,
                data.Length,
                entryCodec,
                alignmentLog2,
                new PakHash256(SHA256.HashData(data))));
        }

        long tocOffset = output.Position;
        writer.Write(toc.Count);
        Span<byte> hashBytes = stackalloc byte[32];
        foreach (PakEntry entry in toc)
        {
            writer.Write(entry.Path);
            writer.Write(entry.Offset);
            writer.Write(entry.CompressedSize);
            writer.Write(entry.UncompressedSize);
            writer.Write((byte)entry.Codec);
            writer.Write(entry.AlignmentLog2);
            entry.Sha256.CopyTo(hashBytes);
            writer.Write(hashBytes);
        }

        writer.Write(tocOffset);
        writer.Write(Magic);
    }

    private static IEnumerable<PakArchivePayload> ToPayloads(IEnumerable<(string Path, byte[] Data)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Select(static entry => new PakArchivePayload(entry.Path, entry.Data));
    }

    /// <summary>Opens an archive file and owns its stream.</summary>
    [return: Owned]
    public static AibouPakArchive OpenFile(string filePath, PakCodecRegistry? codecs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Open(file, leaveOpen: false, codecs);
    }

    /// <summary>Reads and validates an archive index.</summary>
    [return: Owned]
    public static AibouPakArchive Open(Stream stream, bool leaveOpen = false, PakCodecRegistry? codecs = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek || stream.Length < 18)
        {
            throw new InvalidDataException("Stream is too small or not seekable; a valid .aiboupak archive is required.");
        }

        try
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            stream.Seek(0, SeekOrigin.Begin);
            if (reader.ReadUInt32() != Magic)
            {
                throw new InvalidDataException("Invalid .aiboupak header magic.");
            }

            ushort version = reader.ReadUInt16();
            if (version != FormatVersion)
            {
                throw new InvalidDataException($"Unsupported .aiboupak version {version}.");
            }

            stream.Seek(-12, SeekOrigin.End);
            long tocOffset = reader.ReadInt64();
            long tocEnd = stream.Length - 12;
            if (reader.ReadUInt32() != Magic || tocOffset < 6 || tocOffset >= tocEnd)
            {
                throw new InvalidDataException("Invalid .aiboupak footer or table offset.");
            }

            stream.Seek(tocOffset, SeekOrigin.Begin);
            int count = reader.ReadInt32();
            if (count < 0 || count > (tocEnd - tocOffset - sizeof(int)) / 53)
            {
                throw new InvalidDataException("Invalid .aiboupak entry count.");
            }

            var entries = new Dictionary<string, PakEntry>(count, StringComparer.OrdinalIgnoreCase);
            Span<byte> hashBytes = stackalloc byte[32];
            for (int i = 0; i < count; i++)
            {
                string path = NormalizePath(reader.ReadString());
                long offset = reader.ReadInt64();
                int compressedSize = reader.ReadInt32();
                int uncompressedSize = reader.ReadInt32();
                PakCodec codec = (PakCodec)reader.ReadByte();
                byte alignmentLog2 = reader.ReadByte();
                stream.ReadExactly(hashBytes);
                if (alignmentLog2 > MaximumAlignmentLog2 ||
                    !Enum.IsDefined(codec) ||
                    path.Length == 0 ||
                    offset < 6 ||
                    offset % (1L << alignmentLog2) != 0 ||
                    compressedSize < 0 ||
                    uncompressedSize < 0 ||
                    offset > tocOffset ||
                    compressedSize > tocOffset - offset ||
                    (codec == PakCodec.None && compressedSize != uncompressedSize))
                {
                    throw new InvalidDataException($"Invalid .aiboupak table entry '{path}'.");
                }

                var entry = new PakEntry(path, offset, compressedSize, uncompressedSize, codec, alignmentLog2, new PakHash256(hashBytes));
                if (!entries.TryAdd(path, entry))
                {
                    throw new InvalidDataException($"Duplicate .aiboupak path '{path}'.");
                }
            }

            if (stream.Position != tocEnd)
            {
                throw new InvalidDataException("Unexpected bytes in the .aiboupak table.");
            }

            return new AibouPakArchive(stream, leaveOpen, entries, codecs ?? new PakCodecRegistry());
        }
        catch
        {
            if (!leaveOpen)
            {
                stream.Dispose();
            }

            throw;
        }
    }

    /// <summary>Reports whether the archive contains an entry with the specified path.</summary>
    public bool Contains(string path) => _entries.ContainsKey(NormalizePath(path));

    /// <summary>Attempts to get entry metadata.</summary>
    public bool TryGetEntry(string path, out PakEntry entry) => _entries.TryGetValue(NormalizePath(path), out entry);

    /// <summary>Opens a streaming read for an entry. Hash verification is enabled by default.</summary>
    public Stream OpenReadStream(string path, bool verifyHash = true)
    {
        if (!TryGetEntry(path, out PakEntry entry))
        {
            throw new FileNotFoundException($"Asset '{path}' not found in .aiboupak archive.", path);
        }

        IPakCodec codec = _codecs.Get(entry.Codec);
        Stream? bounded = new EntrySliceStream(_entryReader, entry.Offset, entry.CompressedSize);
        try
        {
            Stream decoded = codec.Decode(bounded);
            bounded = null;
            return verifyHash ? new HashVerifyingStream(decoded, entry) : decoded;
        }
        finally
        {
            bounded?.Dispose();
        }
    }

    /// <summary>Reads an entry into caller-owned memory and verifies its hash.</summary>
    public void ReadInto(string path, Span<byte> destination)
    {
        if (!TryGetEntry(path, out PakEntry entry))
        {
            throw new FileNotFoundException($"Asset '{path}' not found in .aiboupak archive.", path);
        }

        if (destination.Length != entry.UncompressedSize)
        {
            throw new ArgumentException($"Destination length must be {entry.UncompressedSize} bytes.", nameof(destination));
        }

        using Stream source = OpenReadStream(path);
        source.ReadExactly(destination);
        Span<byte> trailing = stackalloc byte[1];
        if (source.Read(trailing) != 0)
        {
            throw new InvalidDataException($"Entry '{path}' exceeds its declared size.");
        }
    }

    /// <summary>Copies an entry to a caller-owned stream without materializing the full entry.</summary>
    public void CopyTo(string path, [Borrowed] Stream destination, bool verifyHash = true)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using Stream source = OpenReadStream(path, verifyHash);
        source.CopyTo(destination);
        Span<byte> trailing = stackalloc byte[1];
        if (source.Read(trailing) != 0)
        {
            throw new InvalidDataException($"Entry '{path}' exceeds its declared size.");
        }
    }

    /// <summary>Reads and decompresses an entry into a new byte array.</summary>
    public byte[] ReadBytes(string path)
    {
        if (!TryGetEntry(path, out PakEntry entry))
        {
            throw new FileNotFoundException($"Asset '{path}' not found in .aiboupak archive.", path);
        }

        byte[] bytes = new byte[entry.UncompressedSize];
        ReadInto(path, bytes);
        return bytes;
    }

    private static byte GetAlignmentLog2(int alignment)
    {
        if (alignment <= 0 || alignment > (1 << MaximumAlignmentLog2) || (alignment & (alignment - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Pak alignment must be a power of two between 1 and 2^30 bytes.");
        }

        return (byte)System.Numerics.BitOperations.Log2((uint)alignment);
    }

    private static void Align(Stream output, byte alignmentLog2)
    {
        long alignment = 1L << alignmentLog2;
        long padding = (alignment - output.Position % alignment) % alignment;
        if (padding == 0)
        {
            return;
        }

        byte[] zeros = new byte[(int)padding];
        output.Write(zeros);
    }

    private static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string normalized = path.Replace('\\', '/').TrimStart('/');
        if (normalized.Split('/').Any(static part => part is "." or ".." or ""))
        {
            throw new InvalidDataException($"Invalid archive path '{path}'.");
        }

        return normalized;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }

    private sealed class EntryReader
    {
        private readonly Stream _stream;
        private readonly object _readGate = new();

        public EntryReader(Stream stream)
        {
            _stream = stream;
        }

        public int ReadAt(long offset, Span<byte> destination)
        {
            lock (_readGate)
            {
                _stream.Seek(offset, SeekOrigin.Begin);
                return _stream.Read(destination);
            }
        }
    }

    private sealed class EntrySliceStream : Stream
    {
        private readonly EntryReader _reader;
        private readonly long _offset;
        private readonly long _length;
        private long _position;

        public EntrySliceStream(EntryReader reader, long offset, long length)
        {
            _reader = reader;
            _offset = offset;
            _length = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long seekOffset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int bufferOffset, int count) => throw new NotSupportedException();

        public override int Read(Span<byte> buffer)
        {
            int count = (int)Math.Min(buffer.Length, _length - _position);
            if (count == 0)
            {
                return 0;
            }

            int read = _reader.ReadAt(_offset + _position, buffer[..count]);
            _position += read;
            return read;
        }

        public override int Read(byte[] buffer, int bufferOffset, int count) =>
            Read(buffer.AsSpan(bufferOffset, count));
    }

    private sealed class HashVerifyingStream(Stream inner, PakEntry entry) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _read;
        private bool _verified;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => entry.UncompressedSize;
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int bufferOffset, int count) => throw new NotSupportedException();

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }

            int read = inner.Read(buffer);
            if (read > 0)
            {
                _read += read;
                if (_read > entry.UncompressedSize)
                {
                    throw new InvalidDataException($"Entry '{entry.Path}' exceeds its declared size.");
                }

                _hash.AppendData(buffer[..read]);
            }
            else
            {
                Verify();
            }

            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        private void Verify()
        {
            if (_verified)
            {
                return;
            }

            _verified = true;
            Span<byte> actual = stackalloc byte[32];
            Span<byte> expected = stackalloc byte[32];
            _hash.GetHashAndReset(actual);
            entry.Sha256.CopyTo(expected);
            if (_read != entry.UncompressedSize ||
                !CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                throw new InvalidDataException($"Entry '{entry.Path}' failed size or SHA-256 verification.");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                _hash.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
