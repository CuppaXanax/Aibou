using TerraFX.Interop.DirectX;

namespace Aibou.RHI.D3D12;

internal unsafe struct AccelerationStructureEntry
{
    public ID3D12Resource* ResultBuffer;
    public ID3D12Resource* ScratchBuffer;
    public ID3D12Resource* InstanceBuffer;
    public void* InstanceMappedPtr;
    public ulong ResultGpuAddress;
    public ulong ResultSizeBytes;
    public ulong ScratchSizeBytes;
    public RHIBufferHandle IndexBuffer;
    public uint VertexCount;
    public uint VertexStride;
    public uint IndexCount;
    public uint MaxInstances;
    public BindlessDescriptorIndex BindlessIndex;
    public bool IsTopLevel;
    public bool Active;
}
