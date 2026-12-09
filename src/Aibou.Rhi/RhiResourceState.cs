using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public enum RhiResourceState : uint
{
    Undefined = 0,
    Common = 1,
    VertexAndConstantBuffer = 2,
    IndexBuffer = 3,
    RenderTarget = 4,
    UnorderedAccess = 5,
    DepthWrite = 6,
    DepthRead = 7,
    ShaderResource = 8,
    IndirectArgument = 9,
    CopyDest = 10,
    CopySource = 11,
    Present = 12
}
