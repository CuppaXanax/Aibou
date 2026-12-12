using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public enum RhiFormat : byte
{
    Unknown = 0,
    R8G8B8A8_UNorm = 1,
    R8G8B8A8_UNorm_Srgb = 2,
    B8G8R8A8_UNorm = 3,
    R16G16B16A16_Float = 4,
    R16G16_Float = 5,
    R32G32B32A32_Float = 6,
    R32_Float = 7,
    D32_Float = 8,
    D24_UNorm_S8_UInt = 9,
    R16_UInt = 10,
    R32_UInt = 11,
    R8_UNorm = 12,
    R8_UInt = 13,
    D16_UNorm = 14
}
