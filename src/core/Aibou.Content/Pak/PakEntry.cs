namespace Aibou.Content.Pak;

/// <summary>
/// Describes a single indexed asset payload stored inside an <see cref="AibouPakArchive"/>.
/// </summary>
public readonly record struct PakEntry(
    string Path,
    long Offset,
    int CompressedSize,
    int UncompressedSize,
    bool IsCompressed);
