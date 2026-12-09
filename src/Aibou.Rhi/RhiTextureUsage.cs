using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[Flags]
public enum RhiTextureUsage : uint
{
    None = 0,
    ShaderResource = 1 << 0,
    RenderTarget = 1 << 1,
    DepthStencil = 1 << 2,
    UnorderedAccess = 1 << 3,
    CopySrc = 1 << 4,
    CopyDst = 1 << 5
}
