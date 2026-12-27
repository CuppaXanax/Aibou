using Aibou.Core.Memory;

namespace Aibou.RHI.Vulkan;

internal sealed unsafe class VulkanDeviceMemory : IVulkanMemoryBackend
{
    private const int ErrorOutOfHostMemory = -1;
    private const int ErrorOutOfDeviceMemory = -2;
    private readonly VulkanNative _vk;
    private readonly VulkanNative.VkPhysicalDeviceMemoryProperties _properties;
    private readonly VulkanMemoryAllocator _allocator;
    private readonly bool _deviceAddressEnabled;

    internal VulkanDeviceMemory(VulkanNative vk, VulkanNative.VkPhysicalDeviceMemoryProperties properties,
        ulong blockBytes, ulong atomSize, uint maxBlocks, MemoryBudgetTracker? budgets, bool deviceAddressEnabled)
    {
        _vk = vk;
        _properties = properties;
        _deviceAddressEnabled = deviceAddressEnabled;
        _allocator = new VulkanMemoryAllocator(this, blockBytes, atomSize, maxBlocks, budgets);
    }

    internal VulkanMemoryAllocator.Allocation AllocateResource(ulong resource, VulkanMemoryKind kind, out uint flags)
    {
        bool image = kind == VulkanMemoryKind.Image;
        VulkanNative.VkResourceMemoryRequirementsInfo2 info = new()
        {
            sType = image ? VulkanNative.StructureImageMemoryRequirementsInfo2 : VulkanNative.StructureBufferMemoryRequirementsInfo2,
            resource = resource
        };
        VulkanNative.VkMemoryDedicatedRequirements dedicated = new()
        {
            sType = VulkanNative.StructureMemoryDedicatedRequirements
        };
        VulkanNative.VkMemoryRequirements2 result = new()
        {
            sType = VulkanNative.StructureMemoryRequirements2,
            pNext = &dedicated
        };
        if (image)
        {
            _vk.GetImageMemoryRequirements2(_vk.Device, &info, &result);
        }
        else
        {
            _vk.GetBufferMemoryRequirements2(_vk.Device, &info, &result);
        }

        var requirements = result.memoryRequirements;
        bool mapped = kind == VulkanMemoryKind.MappedBuffer;
        int type = VulkanNative.FindMemoryType(requirements.memoryTypeBits,
            mapped ? VulkanNative.MemoryHostVisible : VulkanNative.MemoryDeviceLocal,
            mapped ? VulkanNative.MemoryHostCoherent : 0, _properties);
        flags = _properties.GetMemoryTypeFlags(type);
        bool standalone = dedicated.requiresDedicatedAllocation != 0 || dedicated.prefersDedicatedAllocation != 0;
        return _allocator.Allocate(requirements.size, requirements.alignment, (uint)type, kind, standalone ? resource : 0);
    }

    public (ulong Memory, nint Mapped) Allocate(ulong size, uint type, VulkanMemoryKind kind, ulong dedicatedResource)
    {
        if (size > _properties.GetHeapSize(type))
        {
            throw new InsufficientMemoryException($"Vulkan memory request ({size} bytes) exceeds the selected heap.");
        }

        VulkanNative.VkMemoryDedicatedAllocateInfo dedicated = new()
        {
            sType = VulkanNative.StructureMemoryDedicatedAllocateInfo,
            image = kind == VulkanMemoryKind.Image ? dedicatedResource : 0,
            buffer = kind != VulkanMemoryKind.Image ? dedicatedResource : 0
        };
        VulkanNative.VkMemoryAllocateFlagsInfo deviceAddressFlags = new()
        {
            sType = VulkanNative.StructureMemoryAllocateFlagsInfo,
            pNext = dedicatedResource == 0 ? null : &dedicated,
            flags = _deviceAddressEnabled ? VulkanNative.MemoryAllocateDeviceAddress : 0
        };
        VulkanNative.VkMemoryAllocateInfo info = new()
        {
            sType = VulkanNative.StructureMemoryAllocateInfo,
            pNext = _deviceAddressEnabled
                ? &deviceAddressFlags
                : dedicatedResource == 0 ? null : &dedicated,
            allocationSize = size,
            memoryTypeIndex = type
        };
        ulong memory = 0;
        int result = _vk.AllocateMemory(_vk.Device, &info, null, &memory);
        if (result is ErrorOutOfHostMemory or ErrorOutOfDeviceMemory)
        {
            throw new InsufficientMemoryException($"vkAllocateMemory({size} bytes) failed with VkResult {result}.");
        }

        VulkanNative.Check(result, "vkAllocateMemory");
        void* mapped = null;
        if (kind == VulkanMemoryKind.MappedBuffer)
        {
            result = _vk.MapMemory(_vk.Device, memory, 0, size, 0, &mapped);
            if (result != VulkanNative.Success)
            {
                _vk.FreeMemory(_vk.Device, memory, null);
                VulkanNative.Check(result, "vkMapMemory");
            }
        }

        return (memory, (nint)mapped);
    }

    public void Free(ulong memory, nint mapped)
    {
        if (mapped != 0)
        {
            _vk.UnmapMemory(_vk.Device, memory);
        }

        _vk.FreeMemory(_vk.Device, memory, null);
    }
}
