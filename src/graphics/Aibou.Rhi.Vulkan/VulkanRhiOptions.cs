namespace Aibou.Rhi.Vulkan;

/// <summary>Configuration for a Vulkan RHI device.</summary>
public sealed class VulkanRhiOptions
{
    /// <summary>Gets or sets whether to enable the Khronos validation layer when it is installed.</summary>
    public bool EnableValidation { get; set; }

    /// <summary>Gets or sets whether missing validation support should fail device creation.</summary>
    public bool RequireValidation { get; set; }

    /// <summary>Gets or sets the initial offscreen target width.</summary>
    public uint InitialWidth { get; set; } = 1280;

    /// <summary>Gets or sets the initial offscreen target height.</summary>
    public uint InitialHeight { get; set; } = 720;

    /// <summary>Gets or sets the adapter preference.</summary>
    public RhiAdapterPreference AdapterPreference { get; set; } = RhiAdapterPreference.Default;

    /// <summary>Gets or sets the root-constant dynamic uniform buffer ring capacity in bytes.</summary>
    public int RootConstantRingBytes { get; set; } = 1024 * 1024;
}
