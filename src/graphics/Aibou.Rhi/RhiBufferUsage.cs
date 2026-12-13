using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI buffer usage values.</summary>
[Flags]
public enum RhiBufferUsage : uint
{
    /// <summary>The none option.</summary>
    None = 0,
    /// <summary>The vertex option.</summary>
    Vertex = 1 << 0,
    /// <summary>The index option.</summary>
    Index = 1 << 1,
    /// <summary>The constant option.</summary>
    Constant = 1 << 2,
    /// <summary>The shader resource option.</summary>
    ShaderResource = 1 << 3,
    /// <summary>The unordered access option.</summary>
    UnorderedAccess = 1 << 4,
    /// <summary>The indirect argument option.</summary>
    IndirectArgument = 1 << 5,
    /// <summary>The copy src option.</summary>
    CopySrc = 1 << 6,
    /// <summary>The copy dst option.</summary>
    CopyDst = 1 << 7,
    /// <summary>The acceleration structure option.</summary>
    AccelerationStructure = 1 << 8
}
