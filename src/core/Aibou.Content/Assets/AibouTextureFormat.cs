namespace Aibou.Content.Assets;

/// <summary>Storage encoding used by a cooked texture mip chain.</summary>
public enum AibouTextureFormat : byte
{
    /// <summary>Four 8-bit unsigned normalized channels.</summary>
    Rgba8Unorm,
    /// <summary>Four 8-bit unsigned normalized channels with sRGB transfer.</summary>
    Rgba8Srgb,
    /// <summary>BC4 single-channel block compression.</summary>
    Bc4Unorm,
    /// <summary>BC5 two-channel block compression, used for tangent-space normal maps.</summary>
    Bc5Unorm,
    /// <summary>BC7 block compression.</summary>
    Bc7Unorm,
    /// <summary>BC7 block compression with sRGB transfer.</summary>
    Bc7Srgb,
    /// <summary>ETC2 RGB/RGBA block compression reserved for mobile targets.</summary>
    Etc2,
    /// <summary>ASTC block compression reserved for mobile targets.</summary>
    Astc
}
