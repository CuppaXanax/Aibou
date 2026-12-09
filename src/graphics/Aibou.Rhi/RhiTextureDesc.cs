using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiTextureDesc(
    uint Width,
    uint Height,
    RhiFormat Format,
    RhiTextureUsage Usage,
    uint MipLevels = 1,
    uint ArraySize = 1,
    string? DebugName = null);
