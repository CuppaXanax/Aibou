using System.Diagnostics.CodeAnalysis;
using Aibou.Content.Pak;
using NativeCompressions;

namespace Aibou.Content.Compression;

/// <summary>Creates a codec registry with desktop Zstandard and LZ4 support.</summary>
public static class PakCompressionCodecs
{
    /// <summary>Creates a registry that supports uncompressed, Zstandard, and LZ4 pak entries.</summary>
    public static PakCodecRegistry CreateRegistry() =>
        new PakCodecRegistry()
            .Register(new ZstandardPakCodec())
            .Register(new Lz4PakCodec());

    private sealed class ZstandardPakCodec : IPakCodec
    {
        public PakCodec Codec => PakCodec.Zstandard;

        [SuppressMessage("Reliability", "CA2000", Justification = "The returned wrapper owns and disposes the decoder and encoded stream.")]
        public Stream Decode(Stream encodedStream)
        {
            ArgumentNullException.ThrowIfNull(encodedStream);
            var decoder = new ZstandardDecoder();
            try
            {
                var stream = new ZstandardStream(encodedStream, decoder, leaveOpen: true);
                return new DecoderStream(stream, decoder, encodedStream);
            }
            catch
            {
                decoder.Dispose();
                encodedStream.Dispose();
                throw;
            }
        }

        public byte[] Encode(ReadOnlySpan<byte> source) => Zstandard.Compress(source.ToArray());
    }

    private sealed class Lz4PakCodec : IPakCodec
    {
        public PakCodec Codec => PakCodec.LZ4;

        [SuppressMessage("Reliability", "CA2000", Justification = "The returned wrapper owns and disposes the decoder and encoded stream.")]
        public Stream Decode(Stream encodedStream)
        {
            ArgumentNullException.ThrowIfNull(encodedStream);
            var decoder = new LZ4Decoder();
            try
            {
                var stream = new LZ4Stream(encodedStream, decoder, leaveOpen: true);
                return new DecoderStream(stream, decoder, encodedStream);
            }
            catch
            {
                decoder.Dispose();
                encodedStream.Dispose();
                throw;
            }
        }

        public byte[] Encode(ReadOnlySpan<byte> source) => LZ4.Compress(source.ToArray());
    }

    private sealed class DecoderStream(Stream stream, IDisposable decoder, Stream source) : Stream
    {
        public override bool CanRead => stream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => stream.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => stream.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => stream.Read(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                stream.Dispose();
                decoder.Dispose();
                source.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
