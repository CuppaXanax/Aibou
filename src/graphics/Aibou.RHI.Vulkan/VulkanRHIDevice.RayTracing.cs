using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;
using Aibou.RHI;

namespace Aibou.RHI.Vulkan;

public sealed unsafe partial class VulkanRHIDevice : IRHIRayTracingCapability, IRHIRayTracingRefitCapability
{
    private const uint RayTracingDescriptorCapacity = 16;
    private readonly Dictionary<uint, AccelerationStructureResource> _accelerationStructures = [];
    private readonly Dictionary<uint, AccelerationStructureResource> _retiredBottomLevels = [];
    private readonly Queue<uint> _freeRayTracingDescriptorIndices = [];
    private uint _nextAccelerationStructureId = 1;
    private uint _rayTracingScratchAlignment = 256;

    private void InitializeRayTracing()
    {
        if (!_rayQueryEnabled)
        {
            return;
        }

        _vk.LoadRayTracingFunctions();
        VulkanNative.VkPhysicalDeviceAccelerationStructurePropertiesKHR accelerationProperties = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceAccelerationStructurePropertiesKHR
        };
        VulkanNative.VkPhysicalDeviceProperties2 properties = new()
        {
            sType = VulkanNative.StructurePhysicalDeviceProperties2,
            pNext = &accelerationProperties
        };
        _vk.GetPhysicalDeviceProperties2(_vk.PhysicalDevice, &properties);
        _rayTracingScratchAlignment = Math.Max(1u, accelerationProperties.minAccelerationStructureScratchOffsetAlignment);
        for (uint index = 0; index < RayTracingDescriptorCapacity; index++)
        {
            _freeRayTracingDescriptorIndices.Enqueue(index);
        }
    }

    private void DisposeRayTracing()
    {
        if (_vk.Device == 0)
        {
            return;
        }

        foreach (AccelerationStructureResource resource in _accelerationStructures.Values.Where(resource => resource.IsTopLevel))
        {
            ReleaseAccelerationStructure(resource);
        }

        foreach (AccelerationStructureResource resource in _accelerationStructures.Values.Where(resource => !resource.IsTopLevel))
        {
            ReleaseAccelerationStructure(resource);
        }

        foreach (AccelerationStructureResource resource in _retiredBottomLevels.Values)
        {
            ReleaseAccelerationStructure(resource);
        }

        _accelerationStructures.Clear();
        _retiredBottomLevels.Clear();
        _freeRayTracingDescriptorIndices.Clear();
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The buffers transfer to the acceleration-structure resource and are released with it.")]
    public RHIAccelerationStructureHandle CreateBottomLevelAS(
        RHIBufferHandle vertexBuffer,
        uint vertexCount,
        uint vertexStride,
        RHIBufferHandle indexBuffer,
        uint indexCount)
    {
        EnsureRayTracingEnabled();
        if (!vertexBuffer.IsValid || !indexBuffer.IsValid || vertexCount == 0 || indexCount == 0 || vertexStride == 0
            || indexCount % 3 != 0)
        {
            throw new ArgumentException("A BLAS requires valid non-empty vertex and triangle index buffers.");
        }

        BufferResource vertices = GetBuffer(vertexBuffer);
        BufferResource indices = GetBuffer(indexBuffer);
        if ((vertices.Usage & RHIBufferUsage.Vertex) == 0 || (indices.Usage & RHIBufferUsage.Index) == 0)
        {
            throw new ArgumentException("BLAS input buffers must have vertex and index usage respectively.");
        }

        if (vertexCount > vertices.Size / vertexStride || indexCount > indices.Size / sizeof(uint))
        {
            throw new ArgumentOutOfRangeException(nameof(vertexCount), "The BLAS input range exceeds its source buffer.");
        }

        if (vertices.DeviceAddress == 0 || indices.DeviceAddress == 0)
        {
            throw new InvalidOperationException("The BLAS input buffers were not created with device-address usage.");
        }

        FlushRayTracingInputUploads(vertices, indices);

        VulkanNative.VkAccelerationStructureGeometryKHR geometry = CreateTriangleGeometry(
            vertices.DeviceAddress,
            vertexCount,
            vertexStride,
            indices.DeviceAddress);
        uint primitiveCount = indexCount / 3;
        VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR buildInfo = CreateBuildInfo(
            VulkanNative.AccelerationStructureTypeBottomLevelKHR,
            VulkanNative.AccelerationStructureBuildFlagPreferFastTraceKHR
                | VulkanNative.AccelerationStructureBuildFlagAllowUpdateKHR,
            &geometry);
        VulkanNative.VkAccelerationStructureBuildSizesInfoKHR sizes = QueryBuildSizes(&buildInfo, primitiveCount);

        RayTracingBuffer? resultBuffer = null;
        RayTracingBuffer? scratchBuffer = null;
        ulong accelerationStructure = 0;
        uint id = 0;
        AccelerationStructureResource? resource = null;
        try
        {
            resultBuffer = CreateRayTracingBuffer(
                sizes.accelerationStructureSize,
                VulkanNative.BufferAccelerationStructureStorage | VulkanNative.BufferShaderDeviceAddress,
                VulkanMemoryKind.Buffer);
            accelerationStructure = CreateAccelerationStructure(
                resultBuffer.Buffer,
                sizes.accelerationStructureSize,
                VulkanNative.AccelerationStructureTypeBottomLevelKHR);
            scratchBuffer = CreateScratchBuffer(Math.Max(sizes.buildScratchSize, sizes.updateScratchSize));

            id = AllocateAccelerationStructureId();
            resource = new AccelerationStructureResource(
                accelerationStructure,
                GetAccelerationStructureAddress(accelerationStructure),
                resultBuffer,
                scratchBuffer,
                sizes.updateScratchSize,
                isTopLevel: false,
                maxInstances: 0,
                vertexCount,
                vertexStride,
                vertices.DeviceAddress,
                indices.DeviceAddress,
                indexBuffer,
                indexCount,
                uint.MaxValue);
            SubmitImmediateRayTracingBuild(commandBuffer =>
            {
                RecordImmediateBottomLevelBuild(
                    commandBuffer,
                    accelerationStructure,
                    resource.ScratchBuffer.DeviceAddress,
                    vertices.DeviceAddress,
                    vertexCount,
                    vertexStride,
                    indices.DeviceAddress,
                    primitiveCount);
            });

            _accelerationStructures.Add(id, resource);
            return new RHIAccelerationStructureHandle(id);
        }
        catch
        {
            if (resource is not null)
            {
                ReleaseAccelerationStructure(resource);
            }
            else
            {
                if (accelerationStructure != 0)
                {
                    _vk.DestroyAccelerationStructureKHR(_vk.Device, accelerationStructure, null);
                }

                scratchBuffer?.Dispose();
                resultBuffer?.Dispose();
            }

            throw;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The buffers transfer to the acceleration-structure resource and are released with it.")]
    public RHIAccelerationStructureHandle CreateTopLevelAS(uint maxInstances)
    {
        EnsureRayTracingEnabled();
        uint capacity = Math.Max(1u, maxInstances);
        if (_freeRayTracingDescriptorIndices.Count == 0)
        {
            throw new InvalidOperationException($"Vulkan supports at most {RayTracingDescriptorCapacity} live TLAS descriptors.");
        }

        uint descriptorIndex = _freeRayTracingDescriptorIndices.Dequeue();
        RayTracingBuffer? resultBuffer = null;
        RayTracingBuffer? scratchBuffer = null;
        ulong accelerationStructure = 0;
        AccelerationStructureResource? resource = null;
        try
        {
            VulkanNative.VkAccelerationStructureGeometryKHR geometry = CreateInstancesGeometry(0);
            VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR buildInfo = CreateBuildInfo(
                VulkanNative.AccelerationStructureTypeTopLevelKHR,
                VulkanNative.AccelerationStructureBuildFlagPreferFastTraceKHR,
                &geometry);
            VulkanNative.VkAccelerationStructureBuildSizesInfoKHR sizes = QueryBuildSizes(&buildInfo, capacity);

            resultBuffer = CreateRayTracingBuffer(
                sizes.accelerationStructureSize,
                VulkanNative.BufferAccelerationStructureStorage | VulkanNative.BufferShaderDeviceAddress,
                VulkanMemoryKind.Buffer);
            accelerationStructure = CreateAccelerationStructure(
                resultBuffer.Buffer,
                sizes.accelerationStructureSize,
                VulkanNative.AccelerationStructureTypeTopLevelKHR);
            scratchBuffer = CreateScratchBuffer(sizes.buildScratchSize);
            uint id = AllocateAccelerationStructureId();
            resource = new AccelerationStructureResource(
                accelerationStructure,
                GetAccelerationStructureAddress(accelerationStructure),
                resultBuffer,
                scratchBuffer,
                sizes.buildScratchSize,
                isTopLevel: true,
                capacity,
                0,
                0,
                0,
                0,
                RHIBufferHandle.Invalid,
                0,
                descriptorIndex);
            WriteRayTracingDescriptor(descriptorIndex, accelerationStructure);
            _accelerationStructures.Add(id, resource);
            return new RHIAccelerationStructureHandle(id);
        }
        catch
        {
            if (resource is not null)
            {
                ReleaseAccelerationStructure(resource);
            }
            else
            {
                if (accelerationStructure != 0)
                {
                    _vk.DestroyAccelerationStructureKHR(_vk.Device, accelerationStructure, null);
                }

                scratchBuffer?.Dispose();
                resultBuffer?.Dispose();
            }

            _freeRayTracingDescriptorIndices.Enqueue(descriptorIndex);
            throw;
        }
    }

    /// <inheritdoc />
    public void UpdateTopLevelAS(
        IRHICommandList commandList,
        RHIAccelerationStructureHandle tlas,
        ReadOnlySpan<RHIRayTracingInstance> instances)
    {
        VulkanCommandList vulkanCommandList = ValidateRayTracingCommandList(commandList);
        AccelerationStructureResource topLevel = GetAccelerationStructure(tlas, isTopLevel: true);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)instances.Length, topLevel.MaxInstances, nameof(instances));

        VulkanNative.VkAccelerationStructureInstanceKHR[] nativeInstances = new VulkanNative.VkAccelerationStructureInstanceKHR[instances.Length];
        HashSet<uint> referencedBottomLevels = [];
        int written = 0;
        foreach (ref readonly RHIRayTracingInstance instance in instances)
        {
            if (!TryGetAccelerationStructure(instance.BlasHandle, out AccelerationStructureResource? bottomLevel)
                || bottomLevel is null
                || bottomLevel.IsTopLevel)
            {
                continue;
            }

            VulkanNative.VkAccelerationStructureInstanceKHR nativeInstance = default;
            WriteInstanceTransform(&nativeInstance, instance.Transform);
            nativeInstance.instanceCustomIndexAndMask = (instance.InstanceId & 0x00FFFFFFu)
                | ((uint)(instance.InstanceMask == 0 ? byte.MaxValue : instance.InstanceMask) << 24);
            nativeInstance.instanceShaderBindingTableRecordOffsetAndFlags =
                (uint)VulkanNative.AccelerationStructureInstanceForceOpaqueKHR << 24;
            nativeInstance.accelerationStructureReference = bottomLevel.Address;
            nativeInstances[written++] = nativeInstance;
            referencedBottomLevels.Add(instance.BlasHandle.Value);
        }

        RayTracingBuffer? instanceBuffer = null;
        try
        {
            instanceBuffer = CreateRayTracingBuffer(
                Math.Max((ulong)sizeof(VulkanNative.VkAccelerationStructureInstanceKHR),
                    checked((ulong)written * (ulong)sizeof(VulkanNative.VkAccelerationStructureInstanceKHR))),
                VulkanNative.BufferAccelerationStructureBuildInputReadOnly | VulkanNative.BufferShaderDeviceAddress,
                VulkanMemoryKind.MappedBuffer);
            if (written != 0)
            {
                ReadOnlySpan<VulkanNative.VkAccelerationStructureInstanceKHR> writtenInstances = nativeInstances.AsSpan(0, written);
                writtenInstances.CopyTo(new Span<VulkanNative.VkAccelerationStructureInstanceKHR>(
                    (void*)instanceBuffer.Allocation.Mapped,
                    written));
                FlushRayTracingMappedBuffer(instanceBuffer);
            }

            VulkanNative.VkAccelerationStructureGeometryKHR geometry = CreateInstancesGeometry(instanceBuffer.DeviceAddress);
            VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR buildInfo = CreateBuildInfo(
                VulkanNative.AccelerationStructureTypeTopLevelKHR,
                VulkanNative.AccelerationStructureBuildFlagPreferFastTraceKHR,
                &geometry);
            buildInfo.dstAccelerationStructure = topLevel.Handle;
            buildInfo.scratchData = topLevel.ScratchBuffer.DeviceAddress;
            VulkanNative.VkAccelerationStructureBuildRangeInfoKHR range = new()
            {
                primitiveCount = (uint)written
            };

            vulkanCommandList.EndRenderingForRayTracing();
            RecordAccelerationStructureBuild(vulkanCommandList.CommandBuffer, &buildInfo, &range);
            topLevel.ReferencedBottomLevels.Clear();
            topLevel.ReferencedBottomLevels.UnionWith(referencedBottomLevels);
            ReleaseUnreferencedRetiredBottomLevels();
            RayTracingBuffer uploadBuffer = instanceBuffer;
            DeferRelease(() => uploadBuffer.Dispose());
            instanceBuffer = null;
        }
        finally
        {
            instanceBuffer?.Dispose();
        }
    }

    /// <inheritdoc />
    public void RefitBottomLevelAS(
        IRHICommandList commandList,
        RHIAccelerationStructureHandle blas,
        RHIBufferHandle vertexBuffer,
        uint vertexCount,
        uint vertexStride)
    {
        VulkanCommandList vulkanCommandList = ValidateRayTracingCommandList(commandList);
        AccelerationStructureResource bottomLevel = GetAccelerationStructure(blas, isTopLevel: false);
        BufferResource vertices = GetBuffer(vertexBuffer);
        BufferResource indices = GetBuffer(bottomLevel.IndexBuffer);
        if ((vertices.Usage & RHIBufferUsage.Vertex) == 0 || vertices.DeviceAddress == 0)
        {
            throw new ArgumentException("The refit vertex buffer must have vertex usage and a device address.", nameof(vertexBuffer));
        }

        if ((indices.Usage & RHIBufferUsage.Index) == 0 || indices.DeviceAddress != bottomLevel.IndexAddress)
        {
            throw new InvalidOperationException("The original BLAS index buffer is no longer available for refitting.");
        }

        if (vertexCount != bottomLevel.VertexCount || vertexStride != bottomLevel.VertexStride
            || vertexCount == 0 || vertexCount > vertices.Size / vertexStride)
        {
            throw new ArgumentException("A BLAS refit must preserve the original vertex count and stride.");
        }

        VulkanNative.VkAccelerationStructureGeometryKHR geometry = CreateTriangleGeometry(
            vertices.DeviceAddress,
            vertexCount,
            vertexStride,
            indices.DeviceAddress);
        VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR buildInfo = CreateBuildInfo(
            VulkanNative.AccelerationStructureTypeBottomLevelKHR,
            VulkanNative.AccelerationStructureBuildFlagPreferFastTraceKHR
                | VulkanNative.AccelerationStructureBuildFlagAllowUpdateKHR,
            &geometry);
        buildInfo.mode = VulkanNative.AccelerationStructureBuildModeUpdateKHR;
        buildInfo.srcAccelerationStructure = bottomLevel.Handle;
        buildInfo.dstAccelerationStructure = bottomLevel.Handle;
        buildInfo.scratchData = bottomLevel.ScratchBuffer.DeviceAddress;
        VulkanNative.VkAccelerationStructureBuildRangeInfoKHR range = new()
        {
            primitiveCount = bottomLevel.IndexCount / 3
        };

        vulkanCommandList.EndRenderingForRayTracing();
        RecordAccelerationStructureBuild(vulkanCommandList.CommandBuffer, &buildInfo, &range);
    }

    /// <inheritdoc />
    public uint GetAccelerationStructureSrvIndex(RHIAccelerationStructureHandle handle)
    {
        return TryGetAccelerationStructure(handle, out AccelerationStructureResource? resource)
            && resource is { IsTopLevel: true }
            ? resource.DescriptorIndex
            : uint.MaxValue;
    }

    /// <inheritdoc />
    public void DestroyAccelerationStructure(RHIAccelerationStructureHandle handle)
    {
        if (!TryGetAccelerationStructure(handle, out AccelerationStructureResource? resource) || resource is null)
        {
            return;
        }

        if (!resource.IsTopLevel && IsBottomLevelReferenced(handle.Value))
        {
            _accelerationStructures.Remove(handle.Value);
            _retiredBottomLevels.Add(handle.Value, resource);
            return;
        }

        _accelerationStructures.Remove(handle.Value);
        DeferRelease(() =>
        {
            ReleaseAccelerationStructure(resource);
            if (resource.IsTopLevel)
            {
                _freeRayTracingDescriptorIndices.Enqueue(resource.DescriptorIndex);
            }
        });
        if (resource.IsTopLevel)
        {
            ReleaseUnreferencedRetiredBottomLevels();
        }
    }

    private bool IsBottomLevelReferenced(uint handle)
    {
        return _accelerationStructures.Values.Any(
            candidate => candidate.IsTopLevel && candidate.ReferencedBottomLevels.Contains(handle));
    }

    private void ReleaseUnreferencedRetiredBottomLevels()
    {
        foreach ((uint handle, AccelerationStructureResource resource) in _retiredBottomLevels.ToArray())
        {
            if (IsBottomLevelReferenced(handle))
            {
                continue;
            }

            _retiredBottomLevels.Remove(handle);
            DeferRelease(() => ReleaseAccelerationStructure(resource));
        }
    }

    private void EnsureRayTracingEnabled()
    {
        ThrowIfDisposed();
        if (!_rayQueryEnabled)
        {
            throw new NotSupportedException("The selected Vulkan device does not support the required ray-query feature set.");
        }
    }

    private VulkanCommandList ValidateRayTracingCommandList(IRHICommandList commandList)
    {
        ArgumentNullException.ThrowIfNull(commandList);
        EnsureRayTracingEnabled();
        if (commandList is not VulkanCommandList vulkanCommandList || !ReferenceEquals(vulkanCommandList.Owner, this))
        {
            throw new ArgumentException("The command list must belong to this Vulkan device.", nameof(commandList));
        }

        if (!vulkanCommandList.IsOpen)
        {
            throw new InvalidOperationException("Ray-tracing builds require an open Vulkan command list.");
        }

        return vulkanCommandList;
    }

    private AccelerationStructureResource GetAccelerationStructure(RHIAccelerationStructureHandle handle, bool isTopLevel)
    {
        if (!TryGetAccelerationStructure(handle, out AccelerationStructureResource? resource))
        {
            throw new ArgumentException("Invalid or destroyed acceleration-structure handle.", nameof(handle));
        }

        if (resource is null || resource.IsTopLevel != isTopLevel)
        {
            throw new ArgumentException(isTopLevel
                ? "The handle does not refer to a TLAS."
                : "The handle does not refer to a BLAS.", nameof(handle));
        }

        return resource;
    }

    private bool TryGetAccelerationStructure(
        RHIAccelerationStructureHandle handle,
        out AccelerationStructureResource? resource)
    {
        if (!handle.IsValid)
        {
            resource = null;
            return false;
        }

        return _accelerationStructures.TryGetValue(handle.Value, out resource);
    }

    private uint AllocateAccelerationStructureId()
    {
        uint id = _nextAccelerationStructureId++;
        if (id == 0 || _nextAccelerationStructureId == 0)
        {
            throw new InvalidOperationException("Vulkan acceleration-structure handle space is exhausted.");
        }

        return id;
    }

    private VulkanNative.VkAccelerationStructureBuildSizesInfoKHR QueryBuildSizes(
        VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR* buildInfo,
        uint primitiveCount)
    {
        VulkanNative.VkAccelerationStructureBuildSizesInfoKHR sizes = new()
        {
            sType = VulkanNative.StructureAccelerationStructureBuildSizesInfoKHR
        };
        _vk.GetAccelerationStructureBuildSizesKHR(
            _vk.Device,
            VulkanNative.AccelerationStructureBuildTypeDeviceKHR,
            buildInfo,
            &primitiveCount,
            &sizes);
        return sizes;
    }

    private static VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR CreateBuildInfo(
        uint type,
        uint flags,
        VulkanNative.VkAccelerationStructureGeometryKHR* geometry)
    {
        return new VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR
        {
            sType = VulkanNative.StructureAccelerationStructureBuildGeometryInfoKHR,
            type = type,
            flags = flags,
            mode = VulkanNative.AccelerationStructureBuildModeBuildKHR,
            geometryCount = 1,
            pGeometries = geometry
        };
    }

    private static VulkanNative.VkAccelerationStructureGeometryKHR CreateTriangleGeometry(
        ulong vertexAddress,
        uint vertexCount,
        uint vertexStride,
        ulong indexAddress)
    {
        VulkanNative.VkAccelerationStructureGeometryKHR geometry = new()
        {
            sType = VulkanNative.StructureAccelerationStructureGeometryKHR,
            geometryType = VulkanNative.AccelerationStructureGeometryTypeTrianglesKHR,
            geometry = new VulkanNative.VkAccelerationStructureGeometryDataKHR
            {
                triangles = new VulkanNative.VkAccelerationStructureGeometryTrianglesDataKHR
                {
                    sType = VulkanNative.StructureAccelerationStructureGeometryTrianglesDataKHR,
                    vertexFormat = 106,
                    vertexData = vertexAddress,
                    vertexStride = vertexStride,
                    maxVertex = vertexCount - 1,
                    indexType = VulkanNative.IndexTypeUint32,
                    indexData = indexAddress
                }
            },
            flags = VulkanNative.GeometryOpaqueKHR
        };
        return geometry;
    }

    private static VulkanNative.VkAccelerationStructureGeometryKHR CreateInstancesGeometry(ulong instanceAddress)
    {
        return new VulkanNative.VkAccelerationStructureGeometryKHR
        {
            sType = VulkanNative.StructureAccelerationStructureGeometryKHR,
            geometryType = VulkanNative.AccelerationStructureGeometryTypeInstancesKHR,
            geometry = new VulkanNative.VkAccelerationStructureGeometryDataKHR
            {
                instances = new VulkanNative.VkAccelerationStructureGeometryInstancesDataKHR
                {
                    sType = VulkanNative.StructureAccelerationStructureGeometryInstancesDataKHR,
                    data = instanceAddress
                }
            }
        };
    }

    private ulong CreateAccelerationStructure(ulong buffer, ulong size, uint type)
    {
        VulkanNative.VkAccelerationStructureCreateInfoKHR createInfo = new()
        {
            sType = VulkanNative.StructureAccelerationStructureCreateInfoKHR,
            buffer = buffer,
            size = size,
            type = type
        };
        ulong accelerationStructure = 0;
        VulkanNative.Check(
            _vk.CreateAccelerationStructureKHR(_vk.Device, &createInfo, null, &accelerationStructure),
            "vkCreateAccelerationStructureKHR");
        return accelerationStructure;
    }

    private ulong GetAccelerationStructureAddress(ulong accelerationStructure)
    {
        VulkanNative.VkAccelerationStructureDeviceAddressInfoKHR addressInfo = new()
        {
            sType = VulkanNative.StructureAccelerationStructureDeviceAddressInfoKHR,
            accelerationStructure = accelerationStructure
        };
        ulong address = _vk.GetAccelerationStructureDeviceAddressKHR(_vk.Device, &addressInfo);
        if (address == 0)
        {
            throw new InvalidOperationException("vkGetAccelerationStructureDeviceAddressKHR returned a null address.");
        }

        return address;
    }

    private RayTracingBuffer CreateScratchBuffer(ulong size)
    {
        return CreateRayTracingBuffer(
            checked(size + _rayTracingScratchAlignment - 1),
            VulkanNative.BufferStorage | VulkanNative.BufferShaderDeviceAddress,
            VulkanMemoryKind.Buffer,
            alignAddress: true);
    }

    private RayTracingBuffer CreateRayTracingBuffer(
        ulong size,
        uint usage,
        VulkanMemoryKind memoryKind,
        bool alignAddress = false)
    {
        if (size == 0 || size > (ulong)nuint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }

        VulkanNative.VkBufferCreateInfo createInfo = new()
        {
            sType = VulkanNative.StructureBufferCreateInfo,
            size = size,
            usage = usage,
            sharingMode = VulkanNative.SharingExclusive
        };
        ulong buffer = 0;
        VulkanNative.Check(_vk.CreateBuffer(_vk.Device, &createInfo, null, &buffer), "vkCreateBuffer(ray-tracing)");
        VulkanMemoryAllocator.Allocation? allocation = null;
        try
        {
            allocation = _deviceMemory.AllocateResource(buffer, memoryKind, out uint memoryFlags);
            VulkanNative.Check(
                _vk.BindBufferMemory(_vk.Device, buffer, allocation.Memory, allocation.Offset),
                "vkBindBufferMemory(ray-tracing)");
            ulong deviceAddress = 0;
            if ((usage & VulkanNative.BufferShaderDeviceAddress) != 0)
            {
                VulkanNative.VkBufferDeviceAddressInfo addressInfo = new()
                {
                    sType = VulkanNative.StructureBufferDeviceAddressInfo,
                    buffer = buffer
                };
                deviceAddress = _vk.GetBufferDeviceAddress(_vk.Device, &addressInfo);
                if (deviceAddress == 0)
                {
                    throw new InvalidOperationException("vkGetBufferDeviceAddress returned a null address.");
                }

                if (alignAddress)
                {
                    deviceAddress = AlignUp(deviceAddress, _rayTracingScratchAlignment);
                }
            }

            RayTracingBuffer resource = new(_vk, buffer, allocation, size, memoryFlags, deviceAddress);
            allocation = null;
            return resource;
        }
        catch
        {
            _vk.DestroyBuffer(_vk.Device, buffer, null);
            throw;
        }
        finally
        {
            allocation?.Dispose();
        }
    }

    private void FlushRayTracingMappedBuffer(RayTracingBuffer buffer)
    {
        if (buffer.Allocation.Mapped == 0 || (buffer.MemoryFlags & VulkanNative.MemoryHostCoherent) != 0)
        {
            return;
        }

        VulkanNative.VkMappedMemoryRange range = new()
        {
            sType = VulkanNative.StructureMappedMemoryRange,
            memory = buffer.Allocation.Memory,
            offset = buffer.Allocation.Offset,
            size = buffer.Allocation.Size
        };
        VulkanNative.Check(_vk.FlushMappedMemoryRanges(_vk.Device, 1, &range), "vkFlushMappedMemoryRanges(ray-tracing)");
    }

    private void RecordAccelerationStructureBuild(
        nint commandBuffer,
        VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR* buildInfo,
        VulkanNative.VkAccelerationStructureBuildRangeInfoKHR* range)
    {
        RecordRayTracingMemoryBarrier(
            commandBuffer,
            VulkanNative.PipelineStage2AllCommands,
            VulkanNative.Access2MemoryWrite,
            VulkanNative.PipelineStage2AccelerationStructureBuildKHR,
            VulkanNative.Access2AccelerationStructureReadKHR | VulkanNative.Access2AccelerationStructureWriteKHR);
        VulkanNative.VkAccelerationStructureBuildRangeInfoKHR* rangePointer = range;
        VulkanNative.VkAccelerationStructureBuildRangeInfoKHR** rangePointerPointer = &rangePointer;
        _vk.CmdBuildAccelerationStructuresKHR(commandBuffer, 1, buildInfo, rangePointerPointer);
        RecordRayTracingMemoryBarrier(
            commandBuffer,
            VulkanNative.PipelineStage2AccelerationStructureBuildKHR,
            VulkanNative.Access2AccelerationStructureWriteKHR,
            VulkanNative.PipelineStage2AllCommands,
            VulkanNative.Access2AccelerationStructureReadKHR);
    }

    private void RecordRayTracingMemoryBarrier(
        nint commandBuffer,
        ulong sourceStage,
        ulong sourceAccess,
        ulong destinationStage,
        ulong destinationAccess)
    {
        VulkanNative.VkMemoryBarrier2 barrier = new()
        {
            sType = VulkanNative.StructureMemoryBarrier2,
            srcStageMask = sourceStage,
            srcAccessMask = sourceAccess,
            dstStageMask = destinationStage,
            dstAccessMask = destinationAccess
        };
        VulkanNative.VkDependencyInfo dependency = new()
        {
            sType = VulkanNative.StructureDependencyInfo,
            memoryBarrierCount = 1,
            pMemoryBarriers = &barrier
        };
        _vk.CmdPipelineBarrier2(commandBuffer, &dependency);
    }

    private void SubmitImmediateRayTracingBuild(Action<nint> record)
    {
        VulkanNative.VkCommandPoolCreateInfo poolInfo = new()
        {
            sType = VulkanNative.StructureCommandPoolCreateInfo,
            queueFamilyIndex = _queueFamilyIndex
        };
        ulong commandPool = 0;
        VulkanNative.Check(_vk.CreateCommandPool(_vk.Device, &poolInfo, null, &commandPool), "vkCreateCommandPool(ray-tracing)");
        try
        {
            VulkanNative.VkCommandBufferAllocateInfo allocateInfo = new()
            {
                sType = VulkanNative.StructureCommandBufferAllocateInfo,
                commandPool = commandPool,
                level = VulkanNative.CommandBufferLevelPrimary,
                commandBufferCount = 1
            };
            nint commandBuffer = 0;
            VulkanNative.Check(_vk.AllocateCommandBuffers(_vk.Device, &allocateInfo, &commandBuffer), "vkAllocateCommandBuffers(ray-tracing)");
            VulkanNative.VkCommandBufferBeginInfo beginInfo = new()
            {
                sType = VulkanNative.StructureCommandBufferBeginInfo,
                flags = 1
            };
            VulkanNative.Check(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "vkBeginCommandBuffer(ray-tracing)");
            record(commandBuffer);
            VulkanNative.Check(_vk.EndCommandBuffer(commandBuffer), "vkEndCommandBuffer(ray-tracing)");
            VulkanNative.VkCommandBufferSubmitInfo commandInfo = new()
            {
                sType = VulkanNative.StructureCommandBufferSubmitInfo,
                commandBuffer = commandBuffer
            };
            VulkanNative.VkSubmitInfo2 submitInfo = new()
            {
                sType = VulkanNative.StructureSubmitInfo2,
                commandBufferInfoCount = 1,
                pCommandBufferInfos = &commandInfo
            };
            VulkanNative.Check(_vk.QueueSubmit2(_queue, 1, &submitInfo, 0), "vkQueueSubmit2(ray-tracing)");
            VulkanNative.Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle(ray-tracing)");
        }
        finally
        {
            _vk.DestroyCommandPool(_vk.Device, commandPool, null);
        }
    }

    private void RecordImmediateBottomLevelBuild(
        nint commandBuffer,
        ulong accelerationStructure,
        ulong scratchAddress,
        ulong vertexAddress,
        uint vertexCount,
        uint vertexStride,
        ulong indexAddress,
        uint primitiveCount)
    {
        VulkanNative.VkAccelerationStructureGeometryKHR geometry = CreateTriangleGeometry(
            vertexAddress,
            vertexCount,
            vertexStride,
            indexAddress);
        VulkanNative.VkAccelerationStructureBuildGeometryInfoKHR buildInfo = CreateBuildInfo(
            VulkanNative.AccelerationStructureTypeBottomLevelKHR,
            VulkanNative.AccelerationStructureBuildFlagPreferFastTraceKHR
                | VulkanNative.AccelerationStructureBuildFlagAllowUpdateKHR,
            &geometry);
        buildInfo.dstAccelerationStructure = accelerationStructure;
        buildInfo.scratchData = scratchAddress;
        VulkanNative.VkAccelerationStructureBuildRangeInfoKHR range = new()
        {
            primitiveCount = primitiveCount
        };
        RecordAccelerationStructureBuild(commandBuffer, &buildInfo, &range);
    }

    private void FlushRayTracingInputUploads(BufferResource vertices, BufferResource indices)
    {
        if (_frameActive)
        {
            SubmitPendingUploads(_frameSlots[_currentFrameSlot]);
            VulkanNative.Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle(ray-tracing-upload)");
            return;
        }

        List<PendingUpload> pending = _uploadsBeforeFrame
            .Where(upload => upload.Buffer is not null
                && (ReferenceEquals(upload.Buffer, vertices) || ReferenceEquals(upload.Buffer, indices)))
            .ToList();
        if (pending.Count == 0)
        {
            VulkanNative.Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle(ray-tracing-input)");
            return;
        }

        ulong totalBytes = 0;
        List<(PendingUpload Upload, ulong Offset)> copies = new(pending.Count);
        foreach (PendingUpload upload in pending)
        {
            totalBytes = AlignUp(totalBytes, 16);
            copies.Add((upload, totalBytes));
            totalBytes = checked(totalBytes + (ulong)upload.Data.Length);
        }

        using RayTracingBuffer staging = CreateRayTracingBuffer(
            totalBytes,
            VulkanNative.BufferTransferSrc,
            VulkanMemoryKind.MappedBuffer);
        foreach ((PendingUpload upload, ulong offset) in copies)
        {
            upload.Data.AsSpan().CopyTo(new Span<byte>((byte*)staging.Allocation.Mapped + (nint)offset, upload.Data.Length));
        }

        FlushRayTracingMappedBuffer(staging);
        SubmitImmediateRayTracingBuild(commandBuffer =>
        {
            RecordRayTracingMemoryBarrier(
                commandBuffer,
                VulkanNative.PipelineStage2AllCommands,
                VulkanNative.Access2MemoryRead | VulkanNative.Access2MemoryWrite,
                VulkanNative.PipelineStage2Transfer,
                VulkanNative.Access2TransferWrite);
            foreach ((PendingUpload upload, ulong offset) in copies)
            {
                VulkanNative.VkBufferCopy copy = new()
                {
                    srcOffset = offset,
                    dstOffset = upload.DestinationOffset,
                    size = (ulong)upload.Data.Length
                };
                _vk.CmdCopyBuffer(commandBuffer, staging.Buffer, upload.Buffer!.Buffer, 1, &copy);
            }

            RecordRayTracingMemoryBarrier(
                commandBuffer,
                VulkanNative.PipelineStage2Transfer,
                VulkanNative.Access2TransferWrite,
                VulkanNative.PipelineStage2AccelerationStructureBuildKHR,
                VulkanNative.Access2AccelerationStructureReadKHR);
        });
        foreach (PendingUpload upload in pending)
        {
            _uploadsBeforeFrame.Remove(upload);
        }
    }

    private void ReleaseAccelerationStructure(AccelerationStructureResource resource)
    {
        _vk.DestroyAccelerationStructureKHR(_vk.Device, resource.Handle, null);
        resource.ScratchBuffer.Dispose();
        resource.ResultBuffer.Dispose();
    }

    private static void WriteInstanceTransform(
        VulkanNative.VkAccelerationStructureInstanceKHR* nativeInstance,
        System.Numerics.Matrix4x4 transform)
    {
        nativeInstance->transform[0] = transform.M11;
        nativeInstance->transform[1] = transform.M21;
        nativeInstance->transform[2] = transform.M31;
        nativeInstance->transform[3] = transform.M41;
        nativeInstance->transform[4] = transform.M12;
        nativeInstance->transform[5] = transform.M22;
        nativeInstance->transform[6] = transform.M32;
        nativeInstance->transform[7] = transform.M42;
        nativeInstance->transform[8] = transform.M13;
        nativeInstance->transform[9] = transform.M23;
        nativeInstance->transform[10] = transform.M33;
        nativeInstance->transform[11] = transform.M43;
    }

    private sealed class AccelerationStructureResource(
        ulong handle,
        ulong address,
        RayTracingBuffer resultBuffer,
        RayTracingBuffer scratchBuffer,
        ulong scratchSize,
        bool isTopLevel,
        uint maxInstances,
        uint vertexCount,
        uint vertexStride,
        ulong vertexAddress,
        ulong indexAddress,
        RHIBufferHandle indexBuffer,
        uint indexCount,
        uint descriptorIndex)
    {
        internal ulong Handle { get; } = handle;
        internal ulong Address { get; } = address;
        internal RayTracingBuffer ResultBuffer { get; } = resultBuffer;
        internal RayTracingBuffer ScratchBuffer { get; } = scratchBuffer;
        internal ulong ScratchSize { get; } = scratchSize;
        internal bool IsTopLevel { get; } = isTopLevel;
        internal uint MaxInstances { get; } = maxInstances;
        internal uint VertexCount { get; } = vertexCount;
        internal uint VertexStride { get; } = vertexStride;
        internal ulong VertexAddress { get; set; } = vertexAddress;
        internal ulong IndexAddress { get; } = indexAddress;
        internal RHIBufferHandle IndexBuffer { get; } = indexBuffer;
        internal uint IndexCount { get; } = indexCount;
        internal uint DescriptorIndex { get; } = descriptorIndex;
        internal HashSet<uint> ReferencedBottomLevels { get; } = [];
    }

    private sealed class RayTracingBuffer(
        VulkanNative vk,
        ulong buffer,
        VulkanMemoryAllocator.Allocation allocation,
        ulong size,
        uint memoryFlags,
        ulong deviceAddress) : IDisposable
    {
        internal ulong Buffer { get; } = buffer;
        internal VulkanMemoryAllocator.Allocation Allocation { get; } = allocation;
        internal ulong Size { get; } = size;
        internal uint MemoryFlags { get; } = memoryFlags;
        internal ulong DeviceAddress { get; } = deviceAddress;

        public void Dispose()
        {
            if (Buffer != 0)
            {
                vk.DestroyBuffer(vk.Device, Buffer, null);
                Allocation.Dispose();
            }
        }
    }
}
