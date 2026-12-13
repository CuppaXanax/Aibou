using TerraFX.Interop.DirectX;

namespace Aibou.Rhi.D3D12;

internal unsafe struct AccelerationStructureEntry
{
    public ID3D12Resource* ResultBuffer;
    public ID3D12Resource* ScratchBuffer;
    public ID3D12Resource* InstanceBuffer;
    public void* InstanceMappedPtr;
    public ulong ResultGpuAddress;
    public ulong ResultSizeBytes;
    public ulong ScratchSizeBytes;
    public uint MaxInstances;
    public BindlessDescriptorIndex BindlessIndex;
    public bool IsTopLevel;
    public bool Active;
}
