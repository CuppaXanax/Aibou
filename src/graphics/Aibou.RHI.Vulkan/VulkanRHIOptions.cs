namespace Aibou.RHI.Vulkan;

/// <summary>Configuration for a Vulkan RHI device.</summary>
public sealed class VulkanRHIOptions
{
    /// <summary>Gets or sets the additional Vulkan instance extensions required by the windowing system.</summary>
    public IReadOnlyList<string> AdditionalInstanceExtensions { get; set; } = Array.Empty<string>();

    /// <summary>Gets or sets an optional factory that creates a platform surface from the Vulkan instance.</summary>
    public Func<nint, nint>? SurfaceFactory { get; set; }

    /// <summary>Gets or sets whether to enable the Khronos validation layer when it is installed.</summary>
    public bool EnableValidation { get; set; }

    /// <summary>Gets or sets whether missing validation support should fail device creation.</summary>
    public bool RequireValidation { get; set; }

    /// <summary>Gets or sets the initial offscreen target width.</summary>
    public uint InitialWidth { get; set; } = 1280;

    /// <summary>Gets or sets the initial offscreen target height.</summary>
    public uint InitialHeight { get; set; } = 720;

    /// <summary>Gets or sets the adapter preference.</summary>
    public RHIAdapterPreference AdapterPreference { get; set; } = RHIAdapterPreference.Default;

    /// <summary>Gets or sets the optional shader compiler override (e.g., a precompiled <see cref="ShaderVariantArchive"/>).</summary>
    public IShaderCompiler? ShaderCompiler { get; set; }

    /// <summary>Gets or sets the root-constant dynamic uniform buffer ring capacity in bytes.</summary>
    public int RootConstantRingBytes { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets the target size of each shared memory block. Larger resources get their own block.</summary>
    public ulong MemoryBlockBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>Gets or sets the maximum live memory blocks, including dedicated allocations, capped by the device limit.</summary>
    public uint MaxMemoryBlocks { get; set; } = uint.MaxValue;
}
