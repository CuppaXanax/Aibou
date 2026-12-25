namespace Aibou.Rhi.Vulkan;

public sealed unsafe partial class VulkanRhiDevice
{
    private void WriteRayTracingDescriptor(uint index, ulong accelerationStructure)
    {
        if (!_rayQueryEnabled)
        {
            throw new NotSupportedException("The selected Vulkan device does not support ray-query acceleration-structure descriptors.");
        }
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, VulkanBindingAbi.RayTracingDescriptorCount);
        ArgumentOutOfRangeException.ThrowIfZero(accelerationStructure);

        VulkanNative.VkWriteDescriptorSetAccelerationStructureKHR accelerationInfo = new()
        {
            sType = VulkanNative.StructureWriteDescriptorSetAccelerationStructureKHR,
            accelerationStructureCount = 1,
            pAccelerationStructures = &accelerationStructure
        };
        VulkanNative.VkWriteDescriptorSet write = new()
        {
            sType = VulkanNative.StructureWriteDescriptorSet,
            pNext = &accelerationInfo,
            dstSet = _bindlessSampledDescriptorSet,
            dstBinding = VulkanBindingAbi.BindlessAccelerationStructureBinding,
            dstArrayElement = index,
            descriptorCount = 1,
            descriptorType = VulkanNative.DescriptorAccelerationStructureKHR
        };
        _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
    }
}
