using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;

namespace Aibou.RHI.D3D12;

public sealed unsafe partial class D3D12RHIDevice
{
    private const uint RootSignatureDwordLimit = 64;
    private const uint SharedRootConstantWords = 40;
    private const uint MaxConstantBufferBytes = 64 * 1024;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "D3D12SerializeRootSignature populates errorBlob via address-of (&).")]
    internal ID3D12RootSignature* CreateShaderLayoutRootSignature(
        RHIShaderLayout layout,
        bool graphics,
        out ShaderBindingEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(layout);

        IReadOnlyList<RHIShaderBinding> bindings = layout.Bindings;
        entries = new ShaderBindingEntry[bindings.Count];
        // A constants-only pass can share the renderer's b0 signature without invalidating its descriptor tables.
        if (bindings is [{ Kind: RHIBindingKind.UniformBuffer, Register: 0, Space: 0,
            ByteSize: > 0 and <= SharedRootConstantWords * sizeof(uint) } block])
        {
            entries[0] = new ShaderBindingEntry(block.Group, block.Binding, 0, block.ByteSize,
                ShaderBindingParameterKind.RootConstants, block.Kind, block.SampleType, block.SamplerType);
            return RootSignature;
        }
        var parameters = new D3D12_ROOT_PARAMETER[bindings.Count];
        var ranges = new D3D12_DESCRIPTOR_RANGE[bindings.Count];
        var samplers = new D3D12_STATIC_SAMPLER_DESC[bindings.Count];
        var occupiedRegisters = new HashSet<(char Type, uint Space, uint Register)>();
        var useRootConstants = new bool[bindings.Count];
        uint rootCost = 0;
        int parameterCount = 0;
        int samplerCount = 0;

        for (int i = 0; i < bindings.Count; i++)
        {
            RHIShaderBinding binding = bindings[i];
            if (binding.Kind == RHIBindingKind.UniformBuffer && binding.ByteSize > MaxConstantBufferBytes)
            {
                throw new ArgumentException(
                    $"Inline constants at group {binding.Group}, binding {binding.Binding} exceed the D3D12 64-KiB constant-buffer limit.",
                    nameof(layout));
            }
            uint cost = binding.Kind switch
            {
                RHIBindingKind.UniformBuffer when binding.ByteSize > 256 => 2,
                RHIBindingKind.UniformBuffer when binding.ByteSize > 0 => binding.ByteSize / sizeof(uint),
                RHIBindingKind.UniformBuffer or RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.ReadWriteStorageBuffer => 2,
                RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D or RHIBindingKind.StorageTexture2D => 1,
                RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler => 0,
                _ => throw new ArgumentException($"Unsupported shader binding kind {binding.Kind} at group {binding.Group}, binding {binding.Binding}.", nameof(layout))
            };
            rootCost = checked(rootCost + cost);
            useRootConstants[i] = binding.Kind == RHIBindingKind.UniformBuffer &&
                binding.ByteSize is > 0 and <= 256;
        }
        if (rootCost > RootSignatureDwordLimit)
        {
            var candidates = Enumerable.Range(0, bindings.Count)
                .Where(index => useRootConstants[index] && bindings[index].ByteSize > 8)
                .OrderByDescending(index => bindings[index].ByteSize)
                .ToArray();
            foreach (int index in candidates)
            {
                uint constantCost = bindings[index].ByteSize / sizeof(uint);
                rootCost -= constantCost - 2;
                useRootConstants[index] = false;
                if (rootCost <= RootSignatureDwordLimit)
                {
                    break;
                }
            }
        }
        if (rootCost > RootSignatureDwordLimit)
        {
            throw new ArgumentException($"The shader layout requires {rootCost} root-signature DWORDs; D3D12 allows at most {RootSignatureDwordLimit}.", nameof(layout));
        }

        for (int i = 0; i < bindings.Count; i++)
        {
            RHIShaderBinding binding = bindings[i];
            uint shaderRegister = binding.Register;
            uint registerSpace = binding.Space;
            D3D12_SHADER_VISIBILITY visibility = ToD3D12Visibility(binding.Visibility);
            ShaderBindingParameterKind parameterKind;
            D3D12_ROOT_PARAMETER parameter = default;
            uint parameterIndex = 0;
            uint cost;

            switch (binding.Kind)
            {
                case RHIBindingKind.UniformBuffer when binding.ByteSize > 0:
                    if ((binding.ByteSize & 3) != 0)
                    {
                        throw new ArgumentException($"Inline constants at group {binding.Group}, binding {binding.Binding} must have a byte size divisible by four.", nameof(layout));
                    }
                    AddUniqueRegister(occupiedRegisters, 'b', registerSpace, shaderRegister, binding);
                    if (useRootConstants[i])
                    {
                        parameterKind = ShaderBindingParameterKind.RootConstants;
                        cost = binding.ByteSize / sizeof(uint);
                        parameter = new D3D12_ROOT_PARAMETER
                        {
                            ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,
                            ShaderVisibility = visibility,
                            Constants = new D3D12_ROOT_CONSTANTS
                            {
                                ShaderRegister = shaderRegister,
                                RegisterSpace = registerSpace,
                                Num32BitValues = cost
                            }
                        };
                    }
                    else
                    {
                        parameterKind = ShaderBindingParameterKind.RootConstantBuffer;
                        cost = 2;
                        parameter = CreateRootDescriptor(D3D12_ROOT_PARAMETER_TYPE_CBV, visibility, shaderRegister, registerSpace);
                    }
                    break;

                case RHIBindingKind.UniformBuffer:
                    AddUniqueRegister(occupiedRegisters, 'b', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.ConstantBuffer;
                    cost = 2;
                    parameter = CreateRootDescriptor(D3D12_ROOT_PARAMETER_TYPE_CBV, visibility, shaderRegister, registerSpace);
                    break;

                case RHIBindingKind.ReadOnlyStorageBuffer:
                    AddUniqueRegister(occupiedRegisters, 't', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.ShaderResourceBuffer;
                    cost = 2;
                    parameter = CreateRootDescriptor(D3D12_ROOT_PARAMETER_TYPE_SRV, visibility, shaderRegister, registerSpace);
                    break;

                case RHIBindingKind.ReadWriteStorageBuffer:
                    AddUniqueRegister(occupiedRegisters, 'u', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.UnorderedAccessBuffer;
                    cost = 2;
                    parameter = CreateRootDescriptor(D3D12_ROOT_PARAMETER_TYPE_UAV, visibility, shaderRegister, registerSpace);
                    break;

                case RHIBindingKind.Texture2D:
                case RHIBindingKind.DepthTexture2D:
                    AddUniqueRegister(occupiedRegisters, 't', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.SampledTexture;
                    cost = 1;
                    ranges[parameterCount] = CreateDescriptorRange(
                        D3D12_DESCRIPTOR_RANGE_TYPE_SRV, shaderRegister, registerSpace);
                    parameter = CreateRootTable(visibility);
                    break;

                case RHIBindingKind.StorageTexture2D:
                    AddUniqueRegister(occupiedRegisters, 'u', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.StorageTexture;
                    cost = 1;
                    ranges[parameterCount] = CreateDescriptorRange(
                        D3D12_DESCRIPTOR_RANGE_TYPE_UAV, shaderRegister, registerSpace);
                    parameter = CreateRootTable(visibility);
                    break;

                case RHIBindingKind.Sampler:
                case RHIBindingKind.ComparisonSampler:
                    RHIBindingSamplerType expected = binding.Kind == RHIBindingKind.ComparisonSampler
                        ? RHIBindingSamplerType.Comparison
                        : binding.SamplerType;
                    if (expected == RHIBindingSamplerType.None ||
                        (binding.Kind == RHIBindingKind.ComparisonSampler && expected != RHIBindingSamplerType.Comparison))
                    {
                        throw new ArgumentException($"Sampler at group {binding.Group}, binding {binding.Binding} has no compatible sampler type.", nameof(layout));
                    }
                    AddUniqueRegister(occupiedRegisters, 's', registerSpace, shaderRegister, binding);
                    parameterKind = ShaderBindingParameterKind.StaticSampler;
                    cost = 0;
                    samplers[samplerCount++] = CreateStaticSampler(expected, visibility, shaderRegister, registerSpace);
                    break;

                default:
                    throw new ArgumentException($"Unsupported shader binding kind {binding.Kind} at group {binding.Group}, binding {binding.Binding}.", nameof(layout));
            }

            if (cost > 0)
            {
                parameterIndex = (uint)parameterCount;
                parameters[parameterCount++] = parameter;
            }
            entries[i] = new ShaderBindingEntry(
                binding.Group,
                binding.Binding,
                parameterIndex,
                binding.ByteSize,
                parameterKind,
                binding.Kind,
                binding.SampleType,
                binding.SamplerType);
        }

        fixed (D3D12_ROOT_PARAMETER* parameterPtr = parameters)
        fixed (D3D12_DESCRIPTOR_RANGE* rangePtr = ranges)
        fixed (D3D12_STATIC_SAMPLER_DESC* samplerPtr = samplers)
        {
            for (int i = 0; i < parameterCount; i++)
            {
                if (parameters[i].ParameterType == D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE)
                {
                    parameters[i].DescriptorTable.pDescriptorRanges = &rangePtr[i];
                }
            }

            var rootDesc = new D3D12_ROOT_SIGNATURE_DESC
            {
                NumParameters = (uint)parameterCount,
                pParameters = parameterCount == 0 ? null : parameterPtr,
                NumStaticSamplers = (uint)samplerCount,
                pStaticSamplers = samplerCount == 0 ? null : samplerPtr,
                Flags = graphics
                    ? D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT
                    : D3D12_ROOT_SIGNATURE_FLAG_NONE
            };

            ID3DBlob* blob = null;
            ID3DBlob* errorBlob = null;
            int hr = DirectX.D3D12SerializeRootSignature(&rootDesc, D3D_ROOT_SIGNATURE_VERSION_1, &blob, &errorBlob);
            if (hr < 0)
            {
                string error = errorBlob != null
                    ? Marshal.PtrToStringAnsi((nint)errorBlob->GetBufferPointer()) ?? string.Empty
                    : string.Empty;
                if (errorBlob != null)
                {
                    errorBlob->Release();
                }
                throw new InvalidOperationException($"Failed to serialize generated D3D12 root signature: {error}");
            }

            try
            {
                Guid rootSignatureGuid = typeof(ID3D12RootSignature).GUID;
                ID3D12RootSignature* rootSignature = null;
                Marshal.ThrowExceptionForHR(_device->CreateRootSignature(
                    0,
                    blob->GetBufferPointer(),
                    blob->GetBufferSize(),
                    &rootSignatureGuid,
                    (void**)&rootSignature));
                return rootSignature;
            }
            finally
            {
                blob->Release();
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "ID3D12Resource.Map populates mapped via address-of (&).")]
    internal ulong UploadShaderConstants(ReadOnlySpan<uint> values, uint byteSize)
    {
        if (byteSize > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(byteSize), "A constant block cannot exceed the maximum span size.");
        }
        ulong uploadSize = ((ulong)byteSize + 255UL) & ~255UL;
        int slot = _frameSlot;
        ulong offset = (_shaderConstantUploadOffsets[slot] + 255UL) & ~255UL;
        ulong requiredSize = checked(offset + uploadSize);
        if (_shaderConstantUploadCapacities[slot] < requiredSize)
        {
            GrowShaderConstantUploadArena(slot, requiredSize);
        }

        byte* destination = _shaderConstantUploadMapped[slot] + offset;
        new Span<byte>(destination, checked((int)uploadSize)).Clear();
        MemoryMarshal.AsBytes(values).CopyTo(new Span<byte>(destination, checked((int)byteSize)));
        _shaderConstantUploadOffsets[slot] = requiredSize;
        _currentFrameUploadBytes += (ulong)values.Length * sizeof(uint);
        return _shaderConstantUploadArenas[slot]->GetGPUVirtualAddress() + offset;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "ID3D12Resource.Map populates mapped via address-of (&).")]
    private void GrowShaderConstantUploadArena(int slot, ulong requiredSize)
    {
        ulong capacity = _shaderConstantUploadCapacities[slot] == 0
            ? 256UL * 1024
            : _shaderConstantUploadCapacities[slot];
        while (capacity < requiredSize)
        {
            capacity = checked(capacity * 2);
        }

        ID3D12Resource* resource = CreateRawBufferResource(
            capacity,
            D3D12_HEAP_TYPE_UPLOAD,
            D3D12_RESOURCE_STATE_GENERIC_READ,
            D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        try
        {
            var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(resource->Map(0, &readRange, &mapped));
        }
        catch
        {
            ReleaseGpuResource((IUnknown*)resource);
            throw;
        }

        ID3D12Resource* previous = _shaderConstantUploadArenas[slot];
        if (previous != null)
        {
            previous->Unmap(0, null);
            EnqueueDeferredRelease((IUnknown*)previous);
        }
        _shaderConstantUploadArenas[slot] = resource;
        _shaderConstantUploadMapped[slot] = (byte*)mapped;
        _shaderConstantUploadCapacities[slot] = capacity;
    }

    private static D3D12_ROOT_PARAMETER CreateRootDescriptor(
        D3D12_ROOT_PARAMETER_TYPE parameterType,
        D3D12_SHADER_VISIBILITY visibility,
        uint shaderRegister,
        uint registerSpace)
        => new()
        {
            ParameterType = parameterType,
            ShaderVisibility = visibility,
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = shaderRegister, RegisterSpace = registerSpace }
        };

    private static D3D12_ROOT_PARAMETER CreateRootTable(D3D12_SHADER_VISIBILITY visibility)
        => new()
        {
            ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
            ShaderVisibility = visibility,
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1 }
        };

    private static D3D12_DESCRIPTOR_RANGE CreateDescriptorRange(
        D3D12_DESCRIPTOR_RANGE_TYPE rangeType,
        uint shaderRegister,
        uint registerSpace)
        => new()
        {
            RangeType = rangeType,
            NumDescriptors = 1,
            BaseShaderRegister = shaderRegister,
            RegisterSpace = registerSpace,
            OffsetInDescriptorsFromTableStart = 0
        };

    private static D3D12_STATIC_SAMPLER_DESC CreateStaticSampler(
        RHIBindingSamplerType samplerType,
        D3D12_SHADER_VISIBILITY visibility,
        uint shaderRegister,
        uint registerSpace)
    {
        bool comparison = samplerType == RHIBindingSamplerType.Comparison;
        bool filtering = samplerType == RHIBindingSamplerType.Filtering;
        return new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = comparison
                ? (D3D12_FILTER)0x95
                : filtering
                    ? D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR
                    : D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_POINT,
            AddressU = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressV = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            ComparisonFunc = comparison
                ? D3D12_COMPARISON_FUNC.D3D12_COMPARISON_FUNC_LESS_EQUAL
                : D3D12_COMPARISON_FUNC.D3D12_COMPARISON_FUNC_NEVER,
            MaxLOD = float.MaxValue,
            ShaderRegister = shaderRegister,
            RegisterSpace = registerSpace,
            ShaderVisibility = visibility
        };
    }

    private static D3D12_SHADER_VISIBILITY ToD3D12Visibility(RHIBindingVisibility visibility)
    {
        if (visibility == RHIBindingVisibility.None)
        {
            throw new ArgumentException("A shader binding must be visible to at least one stage.", nameof(visibility));
        }
        if ((visibility & RHIBindingVisibility.Compute) != 0)
        {
            return D3D12_SHADER_VISIBILITY_ALL;
        }
        if (visibility == RHIBindingVisibility.Mesh)
        {
            return (D3D12_SHADER_VISIBILITY)7;
        }
        if (visibility == RHIBindingVisibility.Amplification)
        {
            return (D3D12_SHADER_VISIBILITY)6;
        }
        if (visibility == RHIBindingVisibility.Vertex)
        {
            return D3D12_SHADER_VISIBILITY_VERTEX;
        }
        if (visibility == RHIBindingVisibility.Fragment)
        {
            return D3D12_SHADER_VISIBILITY_PIXEL;
        }
        return D3D12_SHADER_VISIBILITY_ALL;
    }

    private static void AddUniqueRegister(
        HashSet<(char Type, uint Space, uint Register)> registers,
        char type,
        uint registerSpace,
        uint shaderRegister,
        RHIShaderBinding binding)
    {
        if (!registers.Add((type, registerSpace, shaderRegister)))
        {
            throw new ArgumentException($"Overlapping native shader register {type}{shaderRegister}, space{registerSpace}, at group {binding.Group}, binding {binding.Binding}.");
        }
    }
}
