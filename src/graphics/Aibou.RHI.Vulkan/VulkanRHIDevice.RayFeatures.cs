namespace Aibou.RHI.Vulkan;

public sealed unsafe partial class VulkanRHIDevice
{
    private bool CanEnableRayQuery(
        VulkanNative.VkPhysicalDeviceVulkan12Features features12,
        VulkanNative.VkPhysicalDeviceAccelerationStructureFeaturesKHR accelerationStructureFeatures,
        VulkanNative.VkPhysicalDeviceRayQueryFeaturesKHR rayQueryFeatures,
        VulkanNative.VkPhysicalDeviceAccelerationStructurePropertiesKHR accelerationStructureProperties,
        bool hasAccelerationStructureExtension,
        bool hasRayQueryExtension,
        bool hasDeferredHostOperationsExtension,
        bool hasBindlessCapacityForRayDescriptors)
    {
        return SupportsDescriptorIndexing &&
            features12.bufferDeviceAddress != 0 &&
            accelerationStructureFeatures.accelerationStructure != 0 &&
            accelerationStructureFeatures.descriptorBindingAccelerationStructureUpdateAfterBind != 0 &&
            rayQueryFeatures.rayQuery != 0 &&
            accelerationStructureProperties.maxPerStageDescriptorUpdateAfterBindAccelerationStructures >= 16 &&
            accelerationStructureProperties.maxDescriptorSetUpdateAfterBindAccelerationStructures >= 16 &&
            hasAccelerationStructureExtension &&
            hasRayQueryExtension &&
            hasDeferredHostOperationsExtension &&
            hasBindlessCapacityForRayDescriptors;
    }
}
