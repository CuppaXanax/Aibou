namespace Aibou.Content.Pak;

/// <summary>Describes a single indexed payload stored inside an <see cref="AibouPakArchive"/>.</summary>
public readonly record struct PakEntry(
    string Path,
    long Offset,
    int CompressedSize,
    int UncompressedSize,
    PakCodec Codec,
    byte AlignmentLog2,
    PakHash256 Sha256)
{
    /// <summary>Gets whether this entry uses a compressed codec.</summary>
    public bool IsCompressed => Codec != PakCodec.None;

    /// <summary>Gets the required payload alignment in bytes.</summary>
    public int Alignment => 1 << AlignmentLog2;
}
