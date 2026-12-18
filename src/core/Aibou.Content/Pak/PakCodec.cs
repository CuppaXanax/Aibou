namespace Aibou.Content.Pak;

/// <summary>Identifies the representation used for one pak payload.</summary>
public enum PakCodec : byte
{
    /// <summary>Uncompressed bytes.</summary>
    None = 0,
    /// <summary>Zstandard frame.</summary>
    Zstandard = 1,
    /// <summary>LZ4 frame.</summary>
    LZ4 = 2
}
