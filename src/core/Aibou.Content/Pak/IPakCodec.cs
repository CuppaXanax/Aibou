using Aibou.Core.Diagnostics;

namespace Aibou.Content.Pak;

/// <summary>Encodes and decodes one pak payload codec.</summary>
public interface IPakCodec
{
    /// <summary>Gets the codec identifier handled by this implementation.</summary>
    PakCodec Codec { get; }

    /// <summary>Creates a decoded stream that owns <paramref name="encodedStream"/>.</summary>
    Stream Decode([TransfersOwnership] Stream encodedStream);

    /// <summary>Encodes bytes for a pak payload.</summary>
    byte[] Encode(ReadOnlySpan<byte> source);
}
