namespace Aibou.RHI.Vulkan;

/// <summary>Defines the stable translation from Aibou HLSL registers to Vulkan descriptor bindings.</summary>
/// <remarks>
/// ABI version 3 compacts HLSL spaces into three descriptor sets. Set 0 contains the explicit space0 resources:
/// b0..b2 at bindings 0..2, t0..t5 at bindings 16..21, u0..u1 at bindings 32..33, and s0..s5 at bindings 48..53.
/// Set 1 contains read-only bindless arrays: space1 t0 at binding 0, space3 t0 at binding 1, and spaces4..8 t0
/// at binding 2. Space9 t0 is a 16-entry acceleration-structure array at binding 3. Set 2 contains the space2 u0
/// bindless UAV array at binding 0. Bindless arrays are bounded to
/// <see cref="MaxBindlessDescriptors"/> descriptors and may be partially populated and updated after binding.
/// Binding b0 is a dynamic uniform buffer, not a push-constant range, so all 40 DWORDs fit Vulkan's guaranteed limits.
/// </remarks>
public static class VulkanBindingAbi
{
    internal const int ConstantBufferCount = 3;
    internal const int ShaderResourceCount = 6;
    internal const int UnorderedAccessCount = 2;
    internal const int SamplerCount = 6;
    internal const int UnorderedAccessStart = ConstantBufferCount + ShaderResourceCount;
    internal const int ExplicitBufferCount = UnorderedAccessStart + UnorderedAccessCount;

    /// <summary>The version included in shader-cache keys and pipeline compatibility checks.</summary>
    public const int Version = 3;

    /// <summary>The descriptor set for explicit HLSL space0 resources.</summary>
    public const uint ExplicitSet = 0;

    /// <summary>The descriptor set for read-only bindless resources.</summary>
    public const uint BindlessSampledImageSet = 1;

    /// <summary>The descriptor set for bindless unordered-access resources.</summary>
    public const uint BindlessUavSet = 2;

    /// <summary>The binding for the space1 Texture2D&lt;float4&gt; bindless array.</summary>
    public const uint BindlessFloatTextureBinding = 0;

    /// <summary>The binding for the space3 Texture2D&lt;uint&gt; bindless array.</summary>
    public const uint BindlessUintTextureBinding = 1;

    /// <summary>The shared binding for StructuredBuffer arrays in spaces4 through 8.</summary>
    public const uint BindlessStructuredBufferBinding = 2;

    /// <summary>The binding for the space9 RaytracingAccelerationStructure array.</summary>
    public const uint BindlessAccelerationStructureBinding = 3;

    /// <summary>The number of bindless ray-tracing acceleration-structure descriptors.</summary>
    public const uint RayTracingDescriptorCount = 16;

    /// <summary>The binding for the space2 RW* bindless array.</summary>
    public const uint BindlessUavBinding = 0;

    /// <summary>The descriptor set binding HLSL b0, backed by a dynamic uniform buffer.</summary>
    public const uint RootConstantsBinding = 0;

    /// <summary>The byte size of the largest Aibou root-constant payload.</summary>
    public const int RootConstantsSizeBytes = 160;

    /// <summary>The base descriptor binding for HLSL b-registers in space0.</summary>
    public const uint ConstantBufferBindingBase = 0;

    /// <summary>The base descriptor binding for HLSL t-registers in space0.</summary>
    public const uint ShaderResourceBindingBase = 16;

    /// <summary>The base descriptor binding for HLSL u-registers in space0.</summary>
    public const uint UnorderedAccessBindingBase = 32;

    /// <summary>The base descriptor binding for HLSL s-registers in space0.</summary>
    public const uint SamplerBindingBase = 48;

    /// <summary>The maximum bindless array size before clamping to physical-device update-after-bind limits.</summary>
    public const uint MaxBindlessDescriptors = 4096;

    /// <summary>Gets the Vulkan descriptor set for an HLSL register space.</summary>
    /// <param name="registerSpace">HLSL register space in the range 0 through 9.</param>
    /// <returns>The compacted Vulkan descriptor set.</returns>
    public static uint GetDescriptorSet(uint registerSpace) => registerSpace switch
    {
        0 => ExplicitSet,
        1 or 3 or >= 4 and <= 9 => BindlessSampledImageSet,
        2 => BindlessUavSet,
        _ => throw new ArgumentOutOfRangeException(nameof(registerSpace), "Vulkan ABI v3 supports HLSL spaces 0 through 9.")
    };

    /// <summary>Gets a descriptor binding for an HLSL register class and register index in space0.</summary>
    /// <param name="registerClass">The HLSL register class: b, t, u, or s.</param>
    /// <param name="registerIndex">The HLSL register number.</param>
    /// <returns>The Vulkan binding number.</returns>
    public static uint GetDescriptorBinding(char registerClass, uint registerIndex)
    {
        uint bindingBase = registerClass switch
        {
            'b' or 'B' => ConstantBufferBindingBase,
            't' or 'T' => ShaderResourceBindingBase,
            'u' or 'U' => UnorderedAccessBindingBase,
            's' or 'S' => SamplerBindingBase,
            _ => throw new ArgumentOutOfRangeException(nameof(registerClass), "Expected an HLSL b, t, u, or s register.")
        };

        return checked(bindingBase + registerIndex);
    }

    /// <summary>Rounds a root-constant ring cursor up to the device's dynamic uniform-buffer alignment.</summary>
    /// <param name="cursor">The current byte cursor.</param>
    /// <param name="minimumOffsetAlignment">The Vulkan minimum uniform-buffer offset alignment.</param>
    /// <returns>The next aligned byte offset.</returns>
    public static ulong AlignDynamicOffset(ulong cursor, ulong minimumOffsetAlignment)
    {
        ulong alignment = Math.Max(1, minimumOffsetAlignment);
        ulong remainder = cursor % alignment;
        return remainder == 0 ? cursor : checked(cursor + alignment - remainder);
    }
}
