using System.Runtime.InteropServices;

namespace Aibou.RHI.Vulkan;

internal sealed unsafe partial class VulkanNative
{
    internal const uint StructureMemoryAllocateFlagsInfo = 1000060000;
    internal const uint StructureBufferDeviceAddressInfo = 1000244001;
    internal const uint StructureAccelerationStructureCreateInfoKHR = 1000150017;
    internal const uint StructureAccelerationStructureDeviceAddressInfoKHR = 1000150002;
    internal const uint StructureAccelerationStructureGeometryTrianglesDataKHR = 1000150005;
    internal const uint StructureAccelerationStructureGeometryInstancesDataKHR = 1000150004;
    internal const uint StructureAccelerationStructureGeometryKHR = 1000150006;
    internal const uint StructureAccelerationStructureBuildGeometryInfoKHR = 1000150000;
    internal const uint StructureAccelerationStructureBuildSizesInfoKHR = 1000150020;
    internal const uint StructurePhysicalDeviceAccelerationStructureFeaturesKHR = 1000150013;
    internal const uint StructurePhysicalDeviceRayQueryFeaturesKHR = 1000348013;
    internal const uint StructurePhysicalDeviceAccelerationStructurePropertiesKHR = 1000150014;
    internal const uint StructureWriteDescriptorSetAccelerationStructureKHR = 1000150007;
    internal const uint DescriptorAccelerationStructureKHR = 1000150000;

    internal const uint MemoryAllocateDeviceAddress = 0x00000002;
    internal const uint BufferShaderDeviceAddress = 0x00020000;
    internal const uint BufferAccelerationStructureStorage = 0x00100000;
    internal const uint BufferAccelerationStructureBuildInputReadOnly = 0x00080000;
    internal const uint AccelerationStructureTypeTopLevelKHR = 0;
    internal const uint AccelerationStructureTypeBottomLevelKHR = 1;
    internal const uint AccelerationStructureBuildTypeDeviceKHR = 1;
    internal const uint AccelerationStructureBuildModeBuildKHR = 0;
    internal const uint AccelerationStructureBuildModeUpdateKHR = 1;
    internal const uint AccelerationStructureBuildFlagAllowUpdateKHR = 0x00000001;
    internal const uint AccelerationStructureBuildFlagPreferFastTraceKHR = 0x00000004;
    internal const uint AccelerationStructureGeometryTypeTrianglesKHR = 0;
    internal const uint AccelerationStructureGeometryTypeInstancesKHR = 2;
    internal const uint GeometryOpaqueKHR = 0x00000001;
    internal const uint IndexTypeUint32 = 1;
    internal const uint AccelerationStructureInstanceForceOpaqueKHR = 0x04;
    internal const ulong PipelineStage2AccelerationStructureBuildKHR = 0x02000000;
    internal const ulong Access2AccelerationStructureReadKHR = 0x00200000;
    internal const ulong Access2AccelerationStructureWriteKHR = 0x00400000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryAllocateFlagsInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint deviceMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferDeviceAddressInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureCreateInfoKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint createFlags;
        internal ulong buffer;
        internal ulong offset;
        internal ulong size;
        internal uint type;
        internal ulong deviceAddress;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureDeviceAddressInfoKHR
    {
        internal uint sType;
        internal void* pNext;
        internal ulong accelerationStructure;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureGeometryTrianglesDataKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint vertexFormat;
        internal ulong vertexData;
        internal ulong vertexStride;
        internal uint maxVertex;
        internal uint indexType;
        internal ulong indexData;
        internal ulong transformData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureGeometryInstancesDataKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint arrayOfPointers;
        internal ulong data;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct VkAccelerationStructureGeometryDataKHR
    {
        [FieldOffset(0)] internal VkAccelerationStructureGeometryTrianglesDataKHR triangles;
        [FieldOffset(0)] internal VkAccelerationStructureGeometryInstancesDataKHR instances;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureGeometryKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint geometryType;
        internal VkAccelerationStructureGeometryDataKHR geometry;
        internal uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureBuildGeometryInfoKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint type;
        internal uint flags;
        internal uint mode;
        internal ulong srcAccelerationStructure;
        internal ulong dstAccelerationStructure;
        internal uint geometryCount;
        internal VkAccelerationStructureGeometryKHR* pGeometries;
        internal VkAccelerationStructureGeometryKHR** ppGeometries;
        internal ulong scratchData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureBuildRangeInfoKHR
    {
        internal uint primitiveCount;
        internal uint primitiveOffset;
        internal uint firstVertex;
        internal uint transformOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureBuildSizesInfoKHR
    {
        internal uint sType;
        internal void* pNext;
        internal ulong accelerationStructureSize;
        internal ulong updateScratchSize;
        internal ulong buildScratchSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkAccelerationStructureInstanceKHR
    {
        internal fixed float transform[12];
        internal uint instanceCustomIndexAndMask;
        internal uint instanceShaderBindingTableRecordOffsetAndFlags;
        internal ulong accelerationStructureReference;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkWriteDescriptorSetAccelerationStructureKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint accelerationStructureCount;
        internal ulong* pAccelerationStructures;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceAccelerationStructureFeaturesKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint accelerationStructure;
        internal uint accelerationStructureCaptureReplay;
        internal uint accelerationStructureIndirectBuild;
        internal uint accelerationStructureHostCommands;
        internal uint descriptorBindingAccelerationStructureUpdateAfterBind;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceRayQueryFeaturesKHR
    {
        internal uint sType;
        internal void* pNext;
        internal uint rayQuery;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceAccelerationStructurePropertiesKHR
    {
        internal uint sType;
        internal void* pNext;
        internal ulong maxGeometryCount;
        internal ulong maxInstanceCount;
        internal ulong maxPrimitiveCount;
        internal uint maxPerStageDescriptorAccelerationStructures;
        internal uint maxPerStageDescriptorUpdateAfterBindAccelerationStructures;
        internal uint maxDescriptorSetAccelerationStructures;
        internal uint maxDescriptorSetUpdateAfterBindAccelerationStructures;
        internal uint minAccelerationStructureScratchOffsetAlignment;
    }

    internal delegate* unmanaged<nint, VkBufferDeviceAddressInfo*, ulong> GetBufferDeviceAddress;
    internal delegate* unmanaged<nint, VkAccelerationStructureCreateInfoKHR*, void*, ulong*, int> CreateAccelerationStructureKHR;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyAccelerationStructureKHR;
    internal delegate* unmanaged<nint, uint, VkAccelerationStructureBuildGeometryInfoKHR*, uint*, VkAccelerationStructureBuildSizesInfoKHR*, void> GetAccelerationStructureBuildSizesKHR;
    internal delegate* unmanaged<nint, uint, VkAccelerationStructureBuildGeometryInfoKHR*, VkAccelerationStructureBuildRangeInfoKHR**, void> CmdBuildAccelerationStructuresKHR;
    internal delegate* unmanaged<nint, VkAccelerationStructureDeviceAddressInfoKHR*, ulong> GetAccelerationStructureDeviceAddressKHR;

    internal void LoadRayTracingFunctions()
    {
        GetBufferDeviceAddress = (delegate* unmanaged<nint, VkBufferDeviceAddressInfo*, ulong>)GetDevice("vkGetBufferDeviceAddress");
        CreateAccelerationStructureKHR = (delegate* unmanaged<nint, VkAccelerationStructureCreateInfoKHR*, void*, ulong*, int>)GetDevice("vkCreateAccelerationStructureKHR");
        DestroyAccelerationStructureKHR = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyAccelerationStructureKHR");
        GetAccelerationStructureBuildSizesKHR = (delegate* unmanaged<nint, uint, VkAccelerationStructureBuildGeometryInfoKHR*, uint*, VkAccelerationStructureBuildSizesInfoKHR*, void>)GetDevice("vkGetAccelerationStructureBuildSizesKHR");
        CmdBuildAccelerationStructuresKHR = (delegate* unmanaged<nint, uint, VkAccelerationStructureBuildGeometryInfoKHR*, VkAccelerationStructureBuildRangeInfoKHR**, void>)GetDevice("vkCmdBuildAccelerationStructuresKHR");
        GetAccelerationStructureDeviceAddressKHR = (delegate* unmanaged<nint, VkAccelerationStructureDeviceAddressInfoKHR*, ulong>)GetDevice("vkGetAccelerationStructureDeviceAddressKHR");
    }
}
