namespace Aibou.Cinematics.Movie;

/// <summary>Image container written for each scheduled movie frame.</summary>
public enum MovieImageFormat
{
    /// <summary>8-bit RGBA PNG; input RGB is treated as linear and encoded to sRGB.</summary>
    Png,

    /// <summary>Uncompressed scanline OpenEXR with four half-float channels.</summary>
    OpenExrHalf,
}
