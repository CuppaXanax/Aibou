namespace Aibou.Content.Pak;

/// <summary>Registry of payload codec implementations available to a pak archive.</summary>
public sealed class PakCodecRegistry
{
    private readonly Dictionary<PakCodec, IPakCodec> _codecs = new()
    {
        [PakCodec.None] = NonePakCodec.Instance
    };

    /// <summary>Registers a payload codec, replacing an existing implementation for its identifier.</summary>
    public PakCodecRegistry Register(IPakCodec codec)
    {
        ArgumentNullException.ThrowIfNull(codec);
        if (!Enum.IsDefined(codec.Codec))
        {
            throw new ArgumentOutOfRangeException(nameof(codec), "The codec identifier is not defined by the pak format.");
        }

        if (codec.Codec == PakCodec.None)
        {
            throw new ArgumentException("The None codec is built into Aibou.Content and cannot be replaced.", nameof(codec));
        }

        _codecs[codec.Codec] = codec;
        return this;
    }

    internal IPakCodec Get(PakCodec codec) =>
        _codecs.TryGetValue(codec, out IPakCodec? implementation)
            ? implementation
            : throw new NotSupportedException(
                $"Pak codec '{codec}' is not registered. Reference Aibou.Content.Compression to read or create this package.");

    private sealed class NonePakCodec : IPakCodec
    {
        public static NonePakCodec Instance { get; } = new();
        public PakCodec Codec => PakCodec.None;
        public Stream Decode(Stream encodedStream) => encodedStream;
        public byte[] Encode(ReadOnlySpan<byte> source) => source.ToArray();
    }
}
