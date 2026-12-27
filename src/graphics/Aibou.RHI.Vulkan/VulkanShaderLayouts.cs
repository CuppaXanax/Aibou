namespace Aibou.RHI.Vulkan;

public sealed unsafe partial class VulkanRHIDevice
{
    internal ulong MinimumUniformBufferOffsetAlignment => _minimumUniformBufferOffsetAlignment;
    internal ulong MinimumStorageBufferOffsetAlignment => _minimumStorageBufferOffsetAlignment;
    internal ulong MaximumUniformBufferRange => _maximumUniformBufferRange;
    internal ulong MaximumStorageBufferRange => _maximumStorageBufferRange;
    internal uint MaximumPushConstantsSize => _maximumPushConstantsSize;

    internal ShaderPipelineLayoutResource CreateShaderPipelineLayout(
        RHIShaderLayout layout,
        params VulkanSpirvReflection.SpirvModuleReflection[] modules)
    {
        ArgumentNullException.ThrowIfNull(layout);
        foreach (VulkanSpirvReflection.SpirvModuleReflection module in modules)
        {
            foreach (var descriptor in module.DescriptorBindings)
            {
                if (descriptor.Set != VulkanBindingAbi.BindlessSampledImageSet ||
                    descriptor.Binding != VulkanBindingAbi.BindlessAccelerationStructureBinding)
                {
                    continue;
                }
                if (!descriptor.IsAccelerationStructure)
                {
                    throw new ArgumentException("Vulkan set 1 binding 3 is reserved for acceleration structures.", nameof(modules));
                }
                if (!_rayQueryEnabled)
                {
                    throw new NotSupportedException("The selected Vulkan device cannot use ray-query acceleration-structure descriptors.");
                }
            }
        }

        List<ShaderBindingPlan> plans = new(layout.Bindings.Count);
        HashSet<(uint Set, uint Binding)> occupied = [];
        uint highestSet = 0;
        int inlineConstantIndex = -1;
        int inlineConstantCount = 0;
        uint pushConstantSize = 0;
        uint pushConstantStages = 0;
        string? pushConstantSignature = null;
        bool hasPushConstantBlock = false;

        foreach (VulkanSpirvReflection.SpirvModuleReflection module in modules)
        {
            if (module.PushConstantBlockSizes.Length > 1)
            {
                throw new NotSupportedException("Vulkan supports one reflected push-constant block per shader stage in generated layouts.");
            }
            if (module.PushConstantBlockSizes.Length == 0)
            {
                continue;
            }
            if (module.PushConstantBlockSizes[0] == 0)
            {
                throw new ArgumentException("A Vulkan push-constant block cannot be empty.", nameof(modules));
            }

            string signature = module.PushConstantBlockSignatures[0];
            if (pushConstantSignature is not null && !StringComparer.Ordinal.Equals(pushConstantSignature, signature))
            {
                throw new ArgumentException("Push-constant blocks in different shader stages must have identical SPIR-V layouts.", nameof(modules));
            }
            pushConstantSignature = signature;
            pushConstantSize = Math.Max(pushConstantSize, module.PushConstantBlockSizes[0]);
            pushConstantStages |= module.StageFlags;
            hasPushConstantBlock = true;
        }

        for (int index = 0; index < layout.Bindings.Count; index++)
        {
            if (layout.Bindings[index].Kind == RHIBindingKind.UniformBuffer && layout.Bindings[index].ByteSize > 0)
            {
                inlineConstantCount++;
                inlineConstantIndex = index;
            }
        }
        if (hasPushConstantBlock && inlineConstantCount != 1)
        {
            throw new ArgumentException("An already-compiled Vulkan push-constant block requires exactly one inline constant binding in the generated layout.", nameof(layout));
        }
        if (hasPushConstantBlock)
        {
            RHIShaderBinding inlineBinding = layout.Bindings[inlineConstantIndex];
            if (inlineBinding.ByteSize > _maximumPushConstantsSize || pushConstantSize > inlineBinding.ByteSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layout),
                    $"The compiled push-constant block requires {pushConstantSize} bytes and the declared range is {inlineBinding.ByteSize}; the selected Vulkan device allows {_maximumPushConstantsSize} bytes.");
            }

            uint visibleStages = GetShaderStageFlags(inlineBinding.Visibility);
            if ((pushConstantStages & ~visibleStages) != 0)
            {
                throw new ArgumentException("The generated inline constant visibility does not include every stage using the SPIR-V push block.", nameof(layout));
            }

            (uint inlineSet, uint inlineNativeBinding) = ResolveNativeBinding(inlineBinding);
            if (modules.Any(module => module.DescriptorBindings.Any(descriptor =>
                descriptor.Set == inlineSet && descriptor.Binding == inlineNativeBinding)))
            {
                throw new ArgumentException("A shader stage cannot use both a descriptor-backed and a push-constant block for the same inline binding.", nameof(layout));
            }
            pushConstantSize = inlineBinding.ByteSize;
        }

        for (int index = 0; index < layout.Bindings.Count; index++)
        {
            RHIShaderBinding binding = layout.Bindings[index];
            (uint set, uint nativeBinding) = ResolveNativeBinding(binding);
            if (!occupied.Add((set, nativeBinding)))
            {
                throw new ArgumentException(
                    $"Shader bindings map to the same Vulkan descriptor {set}:{nativeBinding}.", nameof(layout));
            }

            uint descriptorType = GetDescriptorType(binding);
            uint stageFlags = GetShaderStageFlags(binding.Visibility);
            bool usesPushConstants = index == inlineConstantIndex && hasPushConstantBlock;
            if (binding.ByteSize > _maximumUniformBufferRange && !usesPushConstants)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layout),
                    $"Inline constants at {binding.Group}:{binding.Binding} are {binding.ByteSize} bytes; the selected Vulkan device allows at most {_maximumUniformBufferRange} bytes.");
            }

            if (!usesPushConstants)
            {
                highestSet = Math.Max(highestSet, set);
            }
            plans.Add(new ShaderBindingPlan(index, binding, set, nativeBinding, descriptorType, stageFlags, usesPushConstants));
        }

        bool hasDescriptors = plans.Any(static plan => !plan.UsesPushConstants);
        uint setCount = !hasDescriptors ? 0 : highestSet + 1;
        ulong[] setLayouts = new ulong[setCount];
        ulong pipelineLayout = 0;
        try
        {
            for (uint set = 0; set < setCount; set++)
            {
                ShaderBindingPlan[] setPlans = plans.Where(plan => !plan.UsesPushConstants && plan.Set == set)
                    .OrderBy(plan => plan.NativeBinding)
                    .ToArray();
                VulkanNative.VkDescriptorSetLayoutBinding[] bindings = new VulkanNative.VkDescriptorSetLayoutBinding[setPlans.Length];
                for (int i = 0; i < setPlans.Length; i++)
                {
                    ShaderBindingPlan plan = setPlans[i];
                    bindings[i] = new VulkanNative.VkDescriptorSetLayoutBinding
                    {
                        binding = plan.NativeBinding,
                        descriptorType = plan.DescriptorType,
                        descriptorCount = 1,
                        stageFlags = plan.StageFlags
                    };
                }

                fixed (VulkanNative.VkDescriptorSetLayoutBinding* bindingPointer = bindings)
                {
                    VulkanNative.VkDescriptorSetLayoutCreateInfo info = new()
                    {
                        sType = VulkanNative.StructureDescriptorSetLayoutCreateInfo,
                        bindingCount = (uint)bindings.Length,
                        pBindings = bindings.Length == 0 ? null : bindingPointer
                    };
                    ulong setLayout = 0;
                    VulkanNative.Check(
                        _vk.CreateDescriptorSetLayout(_vk.Device, &info, null, &setLayout),
                        "vkCreateDescriptorSetLayout(shader)");
                    setLayouts[set] = setLayout;
                }
            }

            VulkanNative.VkPushConstantRange pushRange = new()
            {
                stageFlags = pushConstantStages,
                offset = 0,
                size = pushConstantSize
            };
            fixed (ulong* setLayoutPointer = setLayouts)
            {
                VulkanNative.VkPipelineLayoutCreateInfo info = new()
                {
                    sType = VulkanNative.StructurePipelineLayoutCreateInfo,
                    setLayoutCount = setCount,
                    pSetLayouts = setCount == 0 ? null : setLayoutPointer,
                    pushConstantRangeCount = hasPushConstantBlock ? 1u : 0u,
                    pPushConstantRanges = hasPushConstantBlock ? &pushRange : null
                };
                VulkanNative.Check(
                    _vk.CreatePipelineLayout(_vk.Device, &info, null, &pipelineLayout),
                    "vkCreatePipelineLayout(shader)");
            }

            ShaderBindingPlan[][] groups = new ShaderBindingPlan[setCount][];
            for (uint set = 0; set < setCount; set++)
            {
                groups[set] = plans.Where(plan => !plan.UsesPushConstants && plan.Set == set)
                    .OrderBy(plan => plan.NativeBinding)
                    .ToArray();
            }

            return new ShaderPipelineLayoutResource(
                layout,
                pipelineLayout,
                setLayouts,
                plans.ToArray(),
                groups,
                hasPushConstantBlock,
                pushConstantStages);
        }
        catch
        {
            if (pipelineLayout != 0)
            {
                _vk.DestroyPipelineLayout(_vk.Device, pipelineLayout, null);
            }
            foreach (ulong setLayout in setLayouts)
            {
                if (setLayout != 0)
                {
                    _vk.DestroyDescriptorSetLayout(_vk.Device, setLayout, null);
                }
            }
            throw;
        }
    }

    internal void DestroyShaderPipelineLayout(ShaderPipelineLayoutResource resource)
    {
        _vk.DestroyPipelineLayout(_vk.Device, resource.PipelineLayout, null);
        foreach (ulong setLayout in resource.SetLayouts)
        {
            _vk.DestroyDescriptorSetLayout(_vk.Device, setLayout, null);
        }
    }

    internal ulong AllocateShaderDescriptorSet(
        ulong setLayout,
        ShaderBindingPlan[] plans,
        ShaderBindingValue[] values,
        Span<uint> dynamicOffsets,
        out int dynamicOffsetCount)
    {
        FrameSlot slot = GetCurrentFrameSlot();
        foreach (ShaderBindingPlan plan in plans)
        {
            if (!values[plan.ValueIndex].IsSet &&
                plan.Binding.Kind is not (RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler))
            {
                throw new InvalidOperationException(
                    $"Required shader binding {plan.Binding.Group}:{plan.Binding.Binding} ({plan.Binding.Kind}) must be set before using the pipeline.");
            }
        }

        ulong set = AllocateFrameDescriptorSet(slot, setLayout, "vkAllocateDescriptorSets(shader)");

        dynamicOffsetCount = 0;
        foreach (ShaderBindingPlan plan in plans)
        {
            ShaderBindingValue value = values[plan.ValueIndex];
            if (plan.Binding.HasDynamicOffset)
            {
                dynamicOffsets[dynamicOffsetCount++] = value.IsSet ? value.DynamicOffset : 0;
            }

            if (!value.IsSet)
            {
                if (plan.Binding.Kind is RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler)
                {
                    RHIBindingSamplerType sampler = plan.Binding.Kind == RHIBindingKind.ComparisonSampler
                        ? RHIBindingSamplerType.Comparison
                        : plan.Binding.SamplerType == RHIBindingSamplerType.None
                            ? RHIBindingSamplerType.Filtering
                            : plan.Binding.SamplerType;
                    value = new ShaderBindingValue(
                        ShaderBindingValueKind.Sampler,
                        null!,
                        null!,
                        sampler,
                        0,
                        0,
                        0,
                        0);
                }
                else
                {
                    throw new InvalidOperationException(
                        $"Required shader binding {plan.Binding.Group}:{plan.Binding.Binding} ({plan.Binding.Kind}) must be set before using the pipeline.");
                }
            }

            VulkanNative.VkWriteDescriptorSet write = new()
            {
                sType = VulkanNative.StructureWriteDescriptorSet,
                dstSet = set,
                dstBinding = plan.NativeBinding,
                descriptorCount = 1,
                descriptorType = plan.DescriptorType
            };
            if (value.Kind == ShaderBindingValueKind.Buffer)
            {
                VulkanNative.VkDescriptorBufferInfo bufferInfo = new()
                {
                    buffer = value.Buffer.Buffer,
                    offset = plan.Binding.HasDynamicOffset ? 0 : value.Offset,
                    range = value.Range
                };
                write.pBufferInfo = &bufferInfo;
                _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
            }
            else
            {
                VulkanNative.VkDescriptorImageInfo imageInfo = value.Kind switch
                {
                    ShaderBindingValueKind.Texture => new VulkanNative.VkDescriptorImageInfo
                    {
                        imageView = value.Texture.View,
                        imageLayout = value.ImageLayout
                    },
                    ShaderBindingValueKind.Sampler => new VulkanNative.VkDescriptorImageInfo
                    {
                        sampler = GetSampler(value.Sampler)
                    },
                    _ => throw new InvalidOperationException("Unexpected Vulkan shader descriptor value.")
                };
                write.pImageInfo = &imageInfo;
                _vk.UpdateDescriptorSets(_vk.Device, 1, &write, 0, null);
            }
        }

        return set;
    }

    internal void BindShaderDescriptorSet(
        nint commandBuffer,
        ulong pipelineLayout,
        uint bindPoint,
        uint setIndex,
        ulong descriptorSet,
        ReadOnlySpan<uint> dynamicOffsets)
    {
        ulong set = descriptorSet;
        fixed (uint* dynamicOffsetPointer = dynamicOffsets)
        {
            _vk.CmdBindDescriptorSets(
                commandBuffer,
                bindPoint,
                pipelineLayout,
                setIndex,
                1,
                &set,
                (uint)dynamicOffsets.Length,
                dynamicOffsets.IsEmpty ? null : dynamicOffsetPointer);
        }
    }

    internal void RecordPushConstants(
        nint commandBuffer,
        ulong pipelineLayout,
        uint stageFlags,
        ReadOnlySpan<byte> values)
    {
        fixed (byte* valuePointer = values)
        {
            _vk.CmdPushConstants(
                commandBuffer,
                pipelineLayout,
                stageFlags,
                0,
                (uint)values.Length,
                valuePointer);
        }
    }

    internal ulong AllocateShaderConstants(ReadOnlySpan<uint> values, uint byteSize)
    {
        if (byteSize == 0 || byteSize > _maximumUniformBufferRange || byteSize % sizeof(uint) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(byteSize), "Shader constants must have a non-zero word-aligned size within Vulkan's uniform-buffer range.");
        }
        if ((ulong)values.Length * sizeof(uint) > byteSize)
        {
            throw new ArgumentOutOfRangeException(nameof(values), "Shader constant values exceed the declared inline block size.");
        }

        FrameSlot slot = GetCurrentFrameSlot();
        ulong offset = VulkanBindingAbi.AlignDynamicOffset(slot.RootCursor, _minimumUniformBufferOffsetAlignment);
        if (offset > slot.RootEnd || byteSize > slot.RootEnd - offset)
        {
            throw new InvalidOperationException("The per-frame Vulkan dynamic uniform-buffer ring is exhausted.");
        }

        Span<byte> destination = new((byte*)_rootConstantsResource.Mapped + offset, checked((int)byteSize));
        destination.Clear();
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(values).CopyTo(destination);
        FlushMappedMemory(_rootConstantsResource);
        slot.RootCursor = offset + byteSize;
        return offset;
    }

    internal ulong GetShaderSampler(RHIBindingSamplerType sampler) => GetSampler(sampler);

    private ulong GetSampler(RHIBindingSamplerType sampler) => sampler switch
    {
        RHIBindingSamplerType.Filtering => _staticSamplers[0],
        RHIBindingSamplerType.NonFiltering => _staticSamplers[2],
        RHIBindingSamplerType.Comparison => _staticSamplers[1],
        _ => throw new ArgumentOutOfRangeException(nameof(sampler), "A shader sampler must declare filtering, non-filtering, or comparison behavior.")
    };

    private static (uint Set, uint Binding) ResolveNativeBinding(RHIShaderBinding binding)
    {
        char registerClass = binding.Kind switch
        {
            RHIBindingKind.UniformBuffer => 'b',
            RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D => 't',
            RHIBindingKind.ReadWriteStorageBuffer or RHIBindingKind.StorageTexture2D => 'u',
            RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler => 's',
            _ => throw new ArgumentOutOfRangeException(nameof(binding), $"Unsupported Vulkan shader binding kind {binding.Kind}.")
        };

        if (binding.Space == 0)
        {
            return (VulkanBindingAbi.ExplicitSet, VulkanBindingAbi.GetDescriptorBinding(registerClass, binding.Register));
        }

        return (binding.Space, registerClass, binding.Register) switch
        {
            (1, 't', 0) => (VulkanBindingAbi.BindlessSampledImageSet, VulkanBindingAbi.BindlessFloatTextureBinding),
            (3, 't', 0) => (VulkanBindingAbi.BindlessSampledImageSet, VulkanBindingAbi.BindlessUintTextureBinding),
            (4 or 5 or 6 or 7 or 8, 't', 0) => (VulkanBindingAbi.BindlessSampledImageSet, VulkanBindingAbi.BindlessStructuredBufferBinding),
            (9, 't', 0) => (VulkanBindingAbi.BindlessSampledImageSet, VulkanBindingAbi.BindlessAccelerationStructureBinding),
            (2, 'u', 0) => (VulkanBindingAbi.BindlessUavSet, VulkanBindingAbi.BindlessUavBinding),
            _ => throw new NotSupportedException(
                $"Vulkan ABI v{VulkanBindingAbi.Version} has no descriptor mapping for {registerClass}{binding.Register}, space{binding.Space}.")
        };
    }

    private static uint GetDescriptorType(RHIShaderBinding binding) => binding.Kind switch
    {
        RHIBindingKind.UniformBuffer => binding.HasDynamicOffset
            ? VulkanNative.DescriptorUniformBufferDynamic
            : VulkanNative.DescriptorUniformBuffer,
        RHIBindingKind.ReadOnlyStorageBuffer => binding.HasDynamicOffset
            ? VulkanNative.DescriptorStorageBufferDynamic
            : VulkanNative.DescriptorStorageBuffer,
        RHIBindingKind.ReadWriteStorageBuffer => binding.HasDynamicOffset
            ? VulkanNative.DescriptorStorageBufferDynamic
            : VulkanNative.DescriptorStorageBuffer,
        RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D => VulkanNative.DescriptorSampledImage,
        RHIBindingKind.StorageTexture2D => VulkanNative.DescriptorStorageImage,
        RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler => VulkanNative.DescriptorSampler,
        _ => throw new ArgumentOutOfRangeException(nameof(binding), $"Unsupported Vulkan shader binding kind {binding.Kind}.")
    };

    private static uint GetShaderStageFlags(RHIBindingVisibility visibility)
    {
        const RHIBindingVisibility supported = RHIBindingVisibility.Vertex | RHIBindingVisibility.Fragment | RHIBindingVisibility.Compute;
        if ((visibility & ~supported) != 0)
        {
            throw new NotSupportedException("This Vulkan device does not enable mesh or amplification shader stages.");
        }

        uint flags = 0;
        if ((visibility & RHIBindingVisibility.Vertex) != 0)
        {
            flags |= 0x00000001;
        }
        if ((visibility & RHIBindingVisibility.Fragment) != 0)
        {
            flags |= 0x00000010;
        }
        if ((visibility & RHIBindingVisibility.Compute) != 0)
        {
            flags |= 0x00000020;
        }
        if (flags == 0)
        {
            throw new ArgumentException("A Vulkan shader binding must be visible to at least one supported shader stage.", nameof(visibility));
        }
        return flags;
    }

    internal sealed class ShaderPipelineLayoutResource(
        RHIShaderLayout layout,
        ulong pipelineLayout,
        ulong[] setLayouts,
        ShaderBindingPlan[] bindings,
        ShaderBindingPlan[][] setBindings,
        bool usesPushConstants,
        uint pushConstantStageFlags)
    {
        internal RHIShaderLayout Layout { get; } = layout;
        internal ulong PipelineLayout { get; } = pipelineLayout;
        internal ulong[] SetLayouts { get; } = setLayouts;
        internal ShaderBindingPlan[] Bindings { get; } = bindings;
        internal ShaderBindingPlan[][] SetBindings { get; } = setBindings;
        internal bool UsesPushConstants { get; } = usesPushConstants;
        internal uint PushConstantStageFlags { get; } = pushConstantStageFlags;
    }

    internal readonly record struct ShaderBindingPlan(
        int ValueIndex,
        RHIShaderBinding Binding,
        uint Set,
        uint NativeBinding,
        uint DescriptorType,
        uint StageFlags,
        bool UsesPushConstants);

    internal enum ShaderBindingValueKind : byte
    {
        Unset,
        Buffer,
        Texture,
        Sampler,
        InlineConstants
    }

    internal readonly record struct ShaderBindingValue(
        ShaderBindingValueKind Kind,
        BufferResource Buffer,
        TextureResource Texture,
        RHIBindingSamplerType Sampler,
        ulong Offset,
        ulong Range,
        uint DynamicOffset,
        uint ImageLayout)
    {
        internal bool IsSet => Kind != ShaderBindingValueKind.Unset;
    }
}
