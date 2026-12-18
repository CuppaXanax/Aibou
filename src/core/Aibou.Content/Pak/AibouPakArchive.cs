using System.Security.Cryptography;
using System.Text;
using Aibou.Core.Diagnostics;
#if !AIBOU_WEB_NO_NATIVE_COMPRESSION
using NativeCompressions;
#endif

namespace Aibou.Content.Pak;

/// <summary>Reads and writes indexed, aligned .aiboupak archives.</summary>
[MustDispose]
public sealed class AibouPakArchive : IDisposable
{
    private const uint Magic = 0x4B415041;
    private const int PayloadAlignment = 64 * 1024;

    /// <summary>The constant format version value.</summary>
    public const ushort FormatVersion = 1;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly Dictionary<string, PakEntry> _entries;
    private readonly EntryReader _entryReader;

    /// <summary>Gets the entry count.</summary>
    public int EntryCount => _entries.Count;

    /// <summary>Gets the paths.</summary>
    public IReadOnlyCollection<string> Paths => _entries.Keys;

    private AibouPakArchive(Stream stream, bool leaveOpen, Dictionary<string, PakEntry> entries)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        _entries = entries;
        _entryReader = new EntryReader(stream);
    }

    /// <summary>Writes an indexed archive with Zstandard compression when it reduces entry size.</summary>
    public static void Create([Borrowed] Stream output, [Borrowed] IEnumerable<(string Path, byte[] Data)> entries, bool compress = true)
    {
        Create(output, entries, compress ? PakCodec.Zstandard : PakCodec.None, onlyWhenSmaller: true);
    }

    /// <summary>Writes an indexed archive using the requested per-entry codec.</summary>
    public static void Create(
        [Borrowed] Stream output,
        [Borrowed] IEnumerable<(string Path, byte[] Data)> entries,
        PakCodec codec,
        bool onlyWhenSmaller = false)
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

        output.SetLength(0);
        output.Position = 0;
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);

        var toc = new List<PakEntry>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string rawPath, byte[] data) in entries)
        {
            ArgumentNullException.ThrowIfNull(data);
            string path = NormalizePath(rawPath);
            if (path.Length == 0 || !paths.Add(path))
            {
                throw new InvalidDataException($"Archive path '{rawPath}' is empty or duplicated.");
            }

            byte[] payload = data;
            PakCodec entryCodec = codec;
            if (codec != PakCodec.None && data.Length != 0)
            {
#if AIBOU_WEB_NO_NATIVE_COMPRESSION
                throw new PlatformNotSupportedException("Browser-wasm pak compression is unavailable in this build.");
#else
                byte[] candidate = codec switch
                {
                    PakCodec.Zstandard => Zstandard.Compress(data),
                    PakCodec.LZ4 => LZ4.Compress(data),
                    _ => throw new ArgumentOutOfRangeException(nameof(codec))
                };
                if (!onlyWhenSmaller || candidate.Length < data.Length)
                {
                    payload = candidate;
                }
                else
                {
                    entryCodec = PakCodec.None;
                }
#endif
            }

            Align(output);
            long offset = output.Position;
            writer.Write(payload);
            toc.Add(new PakEntry(
                path,
                offset,
                payload.Length,
                data.Length,
                entryCodec,
                Convert.ToHexString(SHA256.HashData(data))));
        }

        long tocOffset = output.Position;
        writer.Write(toc.Count);
        foreach (PakEntry entry in toc)
        {
            writer.Write(entry.Path);
            writer.Write(entry.Offset);
            writer.Write(entry.CompressedSize);
            writer.Write(entry.UncompressedSize);
            writer.Write((byte)entry.Codec);
            writer.Write(Convert.FromHexString(entry.Sha256));
        }

        writer.Write(tocOffset);
        writer.Write(Magic);
    }

    /// <summary>Opens an archive file and owns its stream.</summary>
    [return: Owned]
    public static AibouPakArchive OpenFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Open(file, leaveOpen: false);
    }

    /// <summary>Reads and validates an archive index.</summary>
    [return: Owned]
    public static AibouPakArchive Open(Stream stream, bool leaveOpen = false)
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
            if (count < 0 || count > (tocEnd - tocOffset - sizeof(int)) / 49)
            {
                throw new InvalidDataException("Invalid .aiboupak entry count.");
            }

            var entries = new Dictionary<string, PakEntry>(count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                string path = NormalizePath(reader.ReadString());
                long offset = reader.ReadInt64();
                int compressedSize = reader.ReadInt32();
                int uncompressedSize = reader.ReadInt32();
                PakCodec codec = (PakCodec)reader.ReadByte();
                byte[] hash = reader.ReadBytes(32);
                if (hash.Length != 32 ||
                    !Enum.IsDefined(codec) ||
                    path.Length == 0 ||
                    offset < 6 ||
                    offset % PayloadAlignment != 0 ||
                    compressedSize < 0 ||
                    uncompressedSize < 0 ||
                    offset > tocOffset ||
                    compressedSize > tocOffset - offset ||
                    (codec == PakCodec.None && compressedSize != uncompressedSize))
                {
                    throw new InvalidDataException($"Invalid .aiboupak table entry '{path}'.");
                }

                var entry = new PakEntry(path, offset, compressedSize, uncompressedSize, codec, Convert.ToHexString(hash));
                if (!entries.TryAdd(path, entry))
                {
                    throw new InvalidDataException($"Duplicate .aiboupak path '{path}'.");
                }
            }

            if (stream.Position != tocEnd)
            {
                throw new InvalidDataException("Unexpected bytes in the .aiboupak table.");
            }

            return new AibouPakArchive(stream, leaveOpen, entries);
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

        Stream bounded = new EntrySliceStream(_entryReader, entry.Offset, entry.CompressedSize);
        Stream decoded = CreateEntryStream(entry.Codec, bounded);
        return verifyHash ? new HashVerifyingStream(decoded, entry) : decoded;
    }

    private static Stream CreateEntryStream(PakCodec codec, Stream bounded) =>
        codec switch
        {
            PakCodec.None => bounded,
#if AIBOU_WEB_NO_NATIVE_COMPRESSION
            _ => throw new PlatformNotSupportedException(
                $"The {codec} codec is unavailable in this browser-wasm runtime. Cook web packages without per-entry compression.")
#else
            PakCodec.Zstandard => new ZstandardEntryStream(bounded),
            PakCodec.LZ4 => new Lz4EntryStream(bounded),
            _ => throw new InvalidDataException($"Unsupported codec {codec}.")
#endif
        };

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

    private static void Align(Stream output)
    {
        long padding = (PayloadAlignment - output.Position % PayloadAlignment) % PayloadAlignment;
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

#if !AIBOU_WEB_NO_NATIVE_COMPRESSION
    private sealed class ZstandardEntryStream : Stream
    {
        private readonly NativeCompressions.ZstandardDecoder _decoder;
        private readonly NativeCompressions.ZstandardStream _stream;
        private readonly Stream _source;

        public ZstandardEntryStream(Stream source)
        {
            _source = source;
            _decoder = new NativeCompressions.ZstandardDecoder();
            try
            {
                _stream = new NativeCompressions.ZstandardStream(source, _decoder, leaveOpen: true);
            }
            catch
            {
                _decoder.Dispose();
                _source.Dispose();
                throw;
            }
        }

        public override bool CanRead => _stream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _stream.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => _stream.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _stream.Read(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stream.Dispose();
                _decoder.Dispose();
                _source.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class Lz4EntryStream : Stream
    {
        private readonly LZ4Decoder _decoder;
        private readonly LZ4Stream _stream;
        private readonly Stream _source;

        public Lz4EntryStream(Stream source)
        {
            _source = source;
            _decoder = new LZ4Decoder();
            try
            {
                _stream = new LZ4Stream(source, _decoder, leaveOpen: true);
            }
            catch
            {
                _decoder.Dispose();
                _source.Dispose();
                throw;
            }
        }

        public override bool CanRead => _stream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _stream.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => _stream.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _stream.Read(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _stream.Dispose();
                _decoder.Dispose();
                _source.Dispose();
            }

            base.Dispose(disposing);
        }
    }
#endif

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
            byte[] actual = _hash.GetHashAndReset();
            if (_read != entry.UncompressedSize ||
                !CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(entry.Sha256)))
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
