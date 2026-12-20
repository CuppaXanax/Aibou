namespace Aibou.Rhi.Vulkan;

// Keeping optimal images apart from buffers avoids bufferImageGranularity constraints.
internal enum VulkanMemoryKind
{
    Buffer,
    MappedBuffer,
    Image
}
