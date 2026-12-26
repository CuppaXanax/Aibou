using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI format values.</summary>
public enum RhiFormat : byte
{
    /// <summary>The unknown option.</summary>
    Unknown = 0,
    /// <summary>Four 8-bit unsigned normalized channels in red, green, blue, alpha order.</summary>
    R8G8B8A8_UNorm = 1,
    /// <summary>Four 8-bit channels in red, green, blue, alpha order with sRGB color-space conversion.</summary>
    R8G8B8A8_UNorm_Srgb = 2,
    /// <summary>Four 8-bit unsigned normalized channels in blue, green, red, alpha order.</summary>
    B8G8R8A8_UNorm = 3,
    /// <summary>Four 16-bit floating-point channels in red, green, blue, alpha order.</summary>
    R16G16B16A16_Float = 4,
    /// <summary>Two 16-bit floating-point channels in red, green order.</summary>
    R16G16_Float = 5,
    /// <summary>Four 32-bit floating-point channels in red, green, blue, alpha order.</summary>
    R32G32B32A32_Float = 6,
    /// <summary>One 32-bit floating-point channel.</summary>
    R32_Float = 7,
    /// <summary>32-bit floating-point depth.</summary>
    D32_Float = 8,
    /// <summary>24-bit unsigned normalized depth and 8-bit unsigned integer stencil.</summary>
    D24_UNorm_S8_UInt = 9,
    /// <summary>One 16-bit unsigned integer channel.</summary>
    R16_UInt = 10,
    /// <summary>One 32-bit unsigned integer channel.</summary>
    R32_UInt = 11,
    /// <summary>One 8-bit unsigned normalized channel.</summary>
    R8_UNorm = 12,
    /// <summary>One 8-bit unsigned integer channel.</summary>
    R8_UInt = 13,
    /// <summary>16-bit unsigned normalized depth.</summary>
    D16_UNorm = 14,
    /// <summary>BC4 single-channel block compression.</summary>
    BC4_UNorm = 15,
    /// <summary>BC5 two-channel block compression.</summary>
    BC5_UNorm = 16,
    /// <summary>BC7 block compression.</summary>
    BC7_UNorm = 17,
    /// <summary>BC7 block compression with sRGB conversion.</summary>
    BC7_UNorm_Srgb = 18,
    /// <summary>ETC2 block compression reserved for mobile backends.</summary>
    ETC2_R8G8B8A8_UNorm = 19,
    /// <summary>ASTC 4x4 block compression reserved for mobile backends.</summary>
    ASTC_4x4_UNorm = 20,
    /// <summary>Four normalized 10:10:10:2 unsigned channels, used by HDR10 swap chains.</summary>
    R10G10B10A2_UNorm = 21
}
