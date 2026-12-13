using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI texture usage values.</summary>
[Flags]
public enum RhiTextureUsage : uint
{
    /// <summary>The none option.</summary>
    None = 0,
    /// <summary>The shader resource option.</summary>
    ShaderResource = 1 << 0,
    /// <summary>The render target option.</summary>
    RenderTarget = 1 << 1,
    /// <summary>The depth stencil option.</summary>
    DepthStencil = 1 << 2,
    /// <summary>The unordered access option.</summary>
    UnorderedAccess = 1 << 3,
    /// <summary>The copy src option.</summary>
    CopySrc = 1 << 4,
    /// <summary>The copy dst option.</summary>
    CopyDst = 1 << 5
}
