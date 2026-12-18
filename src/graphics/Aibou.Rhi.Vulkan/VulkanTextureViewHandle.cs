namespace Aibou.Rhi.Vulkan;

/// <summary>Represents a Vulkan view of a texture mip range and array-slice range.</summary>
/// <param name="Value">The non-zero view identifier.</param>
public readonly record struct VulkanTextureViewHandle(uint Value)
{
    /// <summary>Gets whether this handle identifies a texture view.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel.</summary>
    public static VulkanTextureViewHandle Invalid => default;
}
