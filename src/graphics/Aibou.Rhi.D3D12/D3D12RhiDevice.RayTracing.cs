using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Memory;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_FEATURE_LEVEL;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CPU_PAGE_PROPERTY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DEPTH_WRITE_MASK;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FEATURE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILL_MODE;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INDIRECT_ARGUMENT_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_MEMORY_POOL;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_LAYOUT;
using static TerraFX.Interop.DirectX.DXGI_ADAPTER_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;

namespace Aibou.Rhi.D3D12;

public sealed unsafe partial class D3D12RhiDevice
{
    /// <summary>Creates a bottom-level ray-tracing acceleration structure.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "COM QueryInterface populates cmd4 via address-of (&).")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 and ID3D12GraphicsCommandList4 are dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public RhiAccelerationStructureHandle CreateBottomLevelAS(
        RhiBufferHandle vertexBuffer,
        uint vertexCount,
        uint vertexStride,
        RhiBufferHandle indexBuffer,
        uint indexCount)
    {
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }
        if (!vertexBuffer.IsValid || !indexBuffer.IsValid || vertexCount == 0 || indexCount == 0 || vertexStride == 0)
        {
            throw new ArgumentException("Valid non-empty vertex and index buffers are required to build a BLAS.");
        }

        ref readonly var vb = ref _buffers[vertexBuffer.Value];
        ref readonly var ib = ref _buffers[indexBuffer.Value];
        if (!vb.Active || !ib.Active)
        {
            throw new InvalidOperationException("Vertex or index buffer handle is inactive.");
        }

        var geomDesc = new D3D12_RAYTRACING_GEOMETRY_DESC
        {
            Type = D3D12_RAYTRACING_GEOMETRY_TYPE.D3D12_RAYTRACING_GEOMETRY_TYPE_TRIANGLES,
            Flags = D3D12_RAYTRACING_GEOMETRY_FLAGS.D3D12_RAYTRACING_GEOMETRY_FLAG_OPAQUE,
            Anonymous = new D3D12_RAYTRACING_GEOMETRY_DESC._Anonymous_e__Union
            {
                Triangles = new D3D12_RAYTRACING_GEOMETRY_TRIANGLES_DESC
                {
                    Transform3x4 = 0,
                    IndexFormat = DXGI_FORMAT_R32_UINT,
                    VertexFormat = DXGI_FORMAT_R32G32B32_FLOAT,
                    IndexCount = indexCount,
                    VertexCount = vertexCount,
                    IndexBuffer = ib.GpuVirtualAddress,
                    VertexBuffer = new D3D12_GPU_VIRTUAL_ADDRESS_AND_STRIDE
                    {
                        StartAddress = vb.GpuVirtualAddress,
                        StrideInBytes = vertexStride
                    }
                }
            }
        };

        var inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
        {
            Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL,
            Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_TRACE,
            NumDescs = 1,
            DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY,
            Anonymous = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS._Anonymous_e__Union
            {
                pGeometryDescs = &geomDesc
            }
        };

        D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO prebuild = default;
        _device5->GetRaytracingAccelerationStructurePrebuildInfo(&inputs, &prebuild);

        ulong resultSize = (System.Math.Max(256UL, prebuild.ResultDataMaxSizeInBytes) + 255UL) & ~255UL;
        ulong scratchSize = (System.Math.Max(256UL, prebuild.ScratchDataSizeInBytes) + 255UL) & ~255UL;

        ID3D12Resource* resultBuffer = null;
        ID3D12Resource* scratchBuffer = null;
        uint id = 0;
        bool tableSlotAllocated = false;
        try
        {
            resultBuffer = CreateRawBufferResource(
                resultSize,
                D3D12_HEAP_TYPE_DEFAULT,
                D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE,
                D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

            scratchBuffer = CreateRawBufferResource(
                scratchSize,
                D3D12_HEAP_TYPE_DEFAULT,
                D3D12_RESOURCE_STATE_COMMON,
                D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

            ulong resultGpuVa = resultBuffer->GetGPUVirtualAddress();
            ulong scratchGpuVa = scratchBuffer->GetGPUVirtualAddress();

            var buildDesc = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC
            {
                DestAccelerationStructureData = resultGpuVa,
                Inputs = inputs,
                SourceAccelerationStructureData = 0,
                ScratchAccelerationStructureData = scratchGpuVa
            };
            D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC* pBuildDesc = &buildDesc;

            ExecuteImmediateUpload(cmd =>
            {
                Guid cl4Guid = typeof(ID3D12GraphicsCommandList4).GUID;
                ID3D12GraphicsCommandList4* cmd4 = null;
                Marshal.ThrowExceptionForHR(cmd->QueryInterface(&cl4Guid, (void**)&cmd4));
                try
                {
                    var toUav = new D3D12_RESOURCE_BARRIER
                    {
                        Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                        Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                        {
                            pResource = scratchBuffer,
                            Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                            StateBefore = D3D12_RESOURCE_STATE_COMMON,
                            StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS
                        }
                    };
                    cmd->ResourceBarrier(1, &toUav);

                    cmd4->BuildRaytracingAccelerationStructure(pBuildDesc, 0, null);

                    var uavBarrier = new D3D12_RESOURCE_BARRIER
                    {
                        Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV,
                        Anonymous = new D3D12_RESOURCE_BARRIER._Anonymous_e__Union
                        {
                            UAV = new D3D12_RESOURCE_UAV_BARRIER { pResource = resultBuffer }
                        }
                    };
                    cmd->ResourceBarrier(1, &uavBarrier);
                }
                finally
                {
                    if (cmd4 != null)
                    {
                        cmd4->Release();
                    }
                }
            });

            ReleaseGpuResource((IUnknown*)scratchBuffer);
            scratchBuffer = null;

            id = _accelStructures.Allocate();
            tableSlotAllocated = true;
            _accelStructures[id] = new AccelerationStructureEntry
            {
                ResultBuffer = resultBuffer,
                ScratchBuffer = null,
                InstanceBuffer = null,
                InstanceMappedPtr = null,
                ResultGpuAddress = resultGpuVa,
                ResultSizeBytes = resultSize,
                ScratchSizeBytes = 0,
                MaxInstances = 0,
                BindlessIndex = BindlessDescriptorIndex.Invalid,
                IsTopLevel = false,
                Active = true
            };
            resultBuffer = null;
            tableSlotAllocated = false;
            return new RhiAccelerationStructureHandle(id);
        }
        catch
        {
            if (tableSlotAllocated)
            {
                _accelStructures.Release(id);
            }

            if (scratchBuffer != null)
            {
                ReleaseGpuResource((IUnknown*)scratchBuffer);
            }

            if (resultBuffer != null)
            {
                ReleaseGpuResource((IUnknown*)resultBuffer);
            }

            throw;
        }
    }
    /// <summary>Creates a top-level ray-tracing acceleration structure.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "Native resource outputs are conditionally populated and transferred into the handle table.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12Device5 is dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public RhiAccelerationStructureHandle CreateTopLevelAS(uint maxInstances)
    {
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }

        _bindlessSlots.EnsureAvailable(1);
        uint capacity = System.Math.Max(1u, maxInstances);
        var inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
        {
            Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL,
            Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_BUILD,
            NumDescs = capacity,
            DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY
        };

        D3D12_RAYTRACING_ACCELERATION_STRUCTURE_PREBUILD_INFO prebuild = default;
        _device5->GetRaytracingAccelerationStructurePrebuildInfo(&inputs, &prebuild);

        ulong resultSize = (System.Math.Max(256UL, prebuild.ResultDataMaxSizeInBytes) + 255UL) & ~255UL;
        ulong scratchSize = (System.Math.Max(256UL, prebuild.ScratchDataSizeInBytes) + 255UL) & ~255UL;
        // Ring-buffer instance descriptors across FrameLatency slots so CPU never overwrites in-flight GPU TLAS builds.
        ulong instanceSize = (ulong)capacity * (ulong)FrameLatency * (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC);

        ID3D12Resource* resultBuffer = null;
        ID3D12Resource* scratchBuffer = null;
        ID3D12Resource* instanceBuffer = null;
        void* mapped = null;
        bool mappedSuccessfully = false;
        bool bindlessSlotAllocated = false;
        bool tableSlotAllocated = false;
        uint srvSlot = 0;
        uint id = 0;
        try
        {
            resultBuffer = CreateRawBufferResource(
                resultSize,
                D3D12_HEAP_TYPE_DEFAULT,
                D3D12_RESOURCE_STATE_RAYTRACING_ACCELERATION_STRUCTURE,
                D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

            scratchBuffer = CreateRawBufferResource(
                scratchSize,
                D3D12_HEAP_TYPE_DEFAULT,
                D3D12_RESOURCE_STATE_COMMON,
                D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS);

            instanceBuffer = CreateRawBufferResource(
                instanceSize,
                D3D12_HEAP_TYPE_UPLOAD,
                D3D12_RESOURCE_STATE_GENERIC_READ,
                D3D12_RESOURCE_FLAG_NONE);

            var emptyRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(instanceBuffer->Map(0, &emptyRange, &mapped));
            mappedSuccessfully = true;

            ulong resultGpuVa = resultBuffer->GetGPUVirtualAddress();
            srvSlot = (uint)_bindlessSlots.Allocate();
            bindlessSlotAllocated = true;
            var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
            {
                Format = DXGI_FORMAT_UNKNOWN,
                ViewDimension = D3D12_SRV_DIMENSION_RAYTRACING_ACCELERATION_STRUCTURE,
                Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                RaytracingAccelerationStructure = new D3D12_RAYTRACING_ACCELERATION_STRUCTURE_SRV
                {
                    Location = resultGpuVa
                }
            };
            _device->CreateShaderResourceView(null, &srvDesc, GetSrvCpuHandle(srvSlot));

            // Transition persistent scratch buffer to UAV state once.
            ExecuteImmediateUpload(cmd =>
            {
                var toUav = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = scratchBuffer,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = D3D12_RESOURCE_STATE_COMMON,
                        StateAfter = D3D12_RESOURCE_STATE_UNORDERED_ACCESS
                    }
                };
                cmd->ResourceBarrier(1, &toUav);
            });

            id = _accelStructures.Allocate();
            tableSlotAllocated = true;
            _accelStructures[id] = new AccelerationStructureEntry
            {
                ResultBuffer = resultBuffer,
                ScratchBuffer = scratchBuffer,
                InstanceBuffer = instanceBuffer,
                InstanceMappedPtr = mapped,
                ResultGpuAddress = resultGpuVa,
                ResultSizeBytes = resultSize,
                ScratchSizeBytes = scratchSize,
                MaxInstances = capacity,
                BindlessIndex = new BindlessDescriptorIndex(srvSlot),
                IsTopLevel = true,
                Active = true
            };
            resultBuffer = null;
            scratchBuffer = null;
            instanceBuffer = null;
            mappedSuccessfully = false;
            bindlessSlotAllocated = false;
            tableSlotAllocated = false;
            return new RhiAccelerationStructureHandle(id);
        }
        catch
        {
            if (tableSlotAllocated)
            {
                _accelStructures.Release(id);
            }

            if (bindlessSlotAllocated)
            {
                _bindlessSlots.Release((int)srvSlot);
            }

            if (mappedSuccessfully && instanceBuffer != null)
            {
                instanceBuffer->Unmap(0, null);
            }

            if (instanceBuffer != null)
            {
                ReleaseGpuResource((IUnknown*)instanceBuffer);
            }

            if (scratchBuffer != null)
            {
                ReleaseGpuResource((IUnknown*)scratchBuffer);
            }

            if (resultBuffer != null)
            {
                ReleaseGpuResource((IUnknown*)resultBuffer);
            }

            throw;
        }
    }
    /// <summary>Updates a top-level acceleration structure.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12GraphicsCommandList4 is dynamically obtained via COM QueryInterface after RaytracingTier detection.")]
    public void UpdateTopLevelAS(
        IRhiCommandList commandList,
        RhiAccelerationStructureHandle tlas,
        ReadOnlySpan<RhiRayTracingInstance> instances)
    {
        ArgumentNullException.ThrowIfNull(commandList);
        if (_device5 == null || !Capabilities.SupportsRayTracing)
        {
            throw new NotSupportedException("D3D12 adapter does not support DXR 1.1 ray tracing.");
        }
        if (!tlas.IsValid || tlas.Value >= _accelStructures.HandleLimit)
        {
            throw new ArgumentException("Invalid TLAS handle.", nameof(tlas));
        }

        ref var entry = ref _accelStructures[tlas.Value];
        if (!entry.Active || !entry.IsTopLevel)
        {
            throw new InvalidOperationException("Handle does not refer to an active TLAS.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)instances.Length, entry.MaxInstances, nameof(instances));
        var d3dList = (D3D12CommandList)commandList;
        if (d3dList.Native4 == null)
        {
            throw new NotSupportedException("Command list does not support ID3D12GraphicsCommandList4.");
        }

        ulong frameSlotElemOffset = (ulong)_frameSlot * (ulong)entry.MaxInstances;
        ulong frameSlotByteOffset = frameSlotElemOffset * (ulong)sizeof(D3D12_RAYTRACING_INSTANCE_DESC);
        var dst = (D3D12_RAYTRACING_INSTANCE_DESC*)entry.InstanceMappedPtr + frameSlotElemOffset;
        uint written = 0;

        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var src = ref instances[i];
            if (!src.BlasHandle.IsValid || src.BlasHandle.Value >= _accelStructures.HandleLimit)
            {
                continue;
            }

            ref readonly var blas = ref _accelStructures[src.BlasHandle.Value];
            if (!blas.Active || blas.IsTopLevel)
            {
                continue;
            }

            D3D12_RAYTRACING_INSTANCE_DESC* d = dst + written;
            ref readonly var m = ref src.Transform;
            // Transpose upper-left 3x3 + row-4 translation from System.Numerics row-vector Matrix4x4 to DXR 3x4 row-major matrix.
            d->Transform[0] = m.M11;
            d->Transform[1] = m.M21;
            d->Transform[2] = m.M31;
            d->Transform[3] = m.M41;
            d->Transform[4] = m.M12;
            d->Transform[5] = m.M22;
            d->Transform[6] = m.M32;
            d->Transform[7] = m.M42;
            d->Transform[8] = m.M13;
            d->Transform[9] = m.M23;
            d->Transform[10] = m.M33;
            d->Transform[11] = m.M43;
            d->InstanceID = src.InstanceId & 0xFFFFFFu;
            d->InstanceMask = src.InstanceMask == 0 ? 0xFFu : src.InstanceMask;
            d->InstanceContributionToHitGroupIndex = 0;
            d->Flags = (uint)D3D12_RAYTRACING_INSTANCE_FLAGS.D3D12_RAYTRACING_INSTANCE_FLAG_NONE;
            d->AccelerationStructure = blas.ResultGpuAddress;
            written++;
        }

        var buildDesc = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_DESC
        {
            DestAccelerationStructureData = entry.ResultGpuAddress,
            Inputs = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS
            {
                Type = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL,
                Flags = D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAGS.D3D12_RAYTRACING_ACCELERATION_STRUCTURE_BUILD_FLAG_PREFER_FAST_BUILD,
                NumDescs = written,
                DescsLayout = D3D12_ELEMENTS_LAYOUT.D3D12_ELEMENTS_LAYOUT_ARRAY,
                Anonymous = new D3D12_BUILD_RAYTRACING_ACCELERATION_STRUCTURE_INPUTS._Anonymous_e__Union
                {
                    InstanceDescs = written > 0 ? entry.InstanceBuffer->GetGPUVirtualAddress() + frameSlotByteOffset : 0UL
                }
            },
            SourceAccelerationStructureData = 0,
            ScratchAccelerationStructureData = entry.ScratchBuffer->GetGPUVirtualAddress()
        };

        d3dList.Native4->BuildRaytracingAccelerationStructure(&buildDesc, 0, null);

        var uavBarrier = new D3D12_RESOURCE_BARRIER
        {
            Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Anonymous = new D3D12_RESOURCE_BARRIER._Anonymous_e__Union
            {
                UAV = new D3D12_RESOURCE_UAV_BARRIER { pResource = entry.ResultBuffer }
            }
        };
        d3dList.Native->ResourceBarrier(1, &uavBarrier);
    }
    /// <summary>Gets the bindless SRV index for an acceleration structure.</summary>
    public uint GetAccelerationStructureSrvIndex(RhiAccelerationStructureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _accelStructures.HandleLimit)
        {
            return BindlessDescriptorIndex.Invalid.Index;
        }
        ref readonly var entry = ref _accelStructures[handle.Value];
        return entry.Active ? entry.BindlessIndex.Index : BindlessDescriptorIndex.Invalid.Index;
    }
    /// <summary>Destroys an acceleration structure after GPU use retires.</summary>
    public void DestroyAccelerationStructure(RhiAccelerationStructureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _accelStructures.HandleLimit)
        {
            return;
        }

        ref var entry = ref _accelStructures[handle.Value];
        if (!entry.Active)
        {
            return;
        }

        if (entry.InstanceBuffer != null)
        {
            if (entry.InstanceMappedPtr != null)
            {
                entry.InstanceBuffer->Unmap(0, null);
                entry.InstanceMappedPtr = null;
            }
            EnqueueDeferredRelease((IUnknown*)entry.InstanceBuffer);
            entry.InstanceBuffer = null;
        }
        if (entry.ScratchBuffer != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.ScratchBuffer);
            entry.ScratchBuffer = null;
        }
        if (entry.ResultBuffer != null)
        {
            EnqueueDeferredRelease(
                (IUnknown*)entry.ResultBuffer,
                bindlessSlotToFree: entry.BindlessIndex.IsValid ? entry.BindlessIndex.Index : uint.MaxValue,
                accelSlotToFree: handle.Value);
            entry.ResultBuffer = null;
        }

        entry.Active = false;
        entry.BindlessIndex = BindlessDescriptorIndex.Invalid;
    }
}
