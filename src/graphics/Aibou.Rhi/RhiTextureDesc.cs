using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Describes an RHI GPU texture resource.</summary>
/// <param name="Width">The texture width in texels.</param>
/// <param name="Height">The texture height in texels.</param>
/// <param name="Format">The pixel format.</param>
/// <param name="Usage">The allowed texture usage flags.</param>
/// <param name="MipLevels">The number of mipmap levels.</param>
/// <param name="ArraySize">The number of array slices.</param>
/// <param name="DebugName">An optional debug label for graphics diagnostics.</param>
public readonly record struct RhiTextureDesc(
    uint Width,
    uint Height,
    RhiFormat Format,
    RhiTextureUsage Usage,
    uint MipLevels = 1,
    uint ArraySize = 1,
    string? DebugName = null);
