using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[Flags]
public enum RhiBufferUsage : uint
{
    None = 0,
    Vertex = 1 << 0,
    Index = 1 << 1,
    Constant = 1 << 2,
    ShaderResource = 1 << 3,
    UnorderedAccess = 1 << 4,
    IndirectArgument = 1 << 5,
    CopySrc = 1 << 6,
    CopyDst = 1 << 7,
    AccelerationStructure = 1 << 8
}
