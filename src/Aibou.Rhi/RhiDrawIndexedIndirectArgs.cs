using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[StructLayout(LayoutKind.Sequential)]
public struct RhiDrawIndexedIndirectArgs
{
    public uint IndexCountPerInstance;
    public uint InstanceCount;
    public uint StartIndexLocation;
    public int BaseVertexLocation;
    public uint StartInstanceLocation;
}
