namespace Aibou.Rhi.Vulkan;

internal interface IVulkanMemoryBackend
{
    (ulong Memory, nint Mapped) Allocate(ulong size, uint type, VulkanMemoryKind kind, ulong dedicatedResource);
    void Free(ulong memory, nint mapped);
}
