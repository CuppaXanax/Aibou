using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI format values.</summary>
public enum RhiFormat : byte
{
    /// <summary>The unknown option.</summary>
    Unknown = 0,
    /// <summary>The r 8g 8b 8a 8 u norm option.</summary>
    R8G8B8A8_UNorm = 1,
    /// <summary>The r 8g 8b 8a 8 u norm SRGB option.</summary>
    R8G8B8A8_UNorm_Srgb = 2,
    /// <summary>The b 8g 8r 8a 8 u norm option.</summary>
    B8G8R8A8_UNorm = 3,
    /// <summary>The r 16g 16b 16a 16 float option.</summary>
    R16G16B16A16_Float = 4,
    /// <summary>The r 16g 16 float option.</summary>
    R16G16_Float = 5,
    /// <summary>The r 32g 32b 32a 32 float option.</summary>
    R32G32B32A32_Float = 6,
    /// <summary>The r 32 float option.</summary>
    R32_Float = 7,
    /// <summary>The d 32 float option.</summary>
    D32_Float = 8,
    /// <summary>The d 24 u norm s 8 u int option.</summary>
    D24_UNorm_S8_UInt = 9,
    /// <summary>The r 16 u int option.</summary>
    R16_UInt = 10,
    /// <summary>The r 32 u int option.</summary>
    R32_UInt = 11,
    /// <summary>The r 8 u norm option.</summary>
    R8_UNorm = 12,
    /// <summary>The r 8 u int option.</summary>
    R8_UInt = 13,
    /// <summary>The d 16 u norm option.</summary>
    D16_UNorm = 14
}
