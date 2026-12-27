namespace Aibou.RHI.Vulkan;

// Keeping optimal images apart from buffers avoids bufferImageGranularity constraints.
internal enum VulkanMemoryKind
{
    Buffer,
    MappedBuffer,
    Image
}
