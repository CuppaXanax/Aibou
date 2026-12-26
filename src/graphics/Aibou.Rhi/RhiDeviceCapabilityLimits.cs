namespace Aibou.Rhi;

/// <summary>Upper bounds used to emulate a less capable device without enabling unsupported hardware features.</summary>
public readonly record struct RhiDeviceCapabilityLimits
{
    /// <summary>Maximum shader-model major version, or zero to retain the reported version.</summary>
    public int ShaderModelMajor { get; init; }
    /// <summary>Maximum shader-model minor version when the major versions match.</summary>
    public int ShaderModelMinor { get; init; }
    /// <summary>Maximum bindless resource tier.</summary>
    public int BindlessTier { get; init; }
    /// <summary>Maximum mesh shader tier.</summary>
    public int MeshShaderTier { get; init; }
    /// <summary>Maximum ray-tracing tier.</summary>
    public int RayTracingTier { get; init; }
    /// <summary>Whether indirect drawing may be exposed.</summary>
    public bool SupportsIndirectDraw { get; init; }
    /// <summary>Whether wave operations may be exposed.</summary>
    public bool SupportsWaveOps { get; init; }
    /// <summary>Maximum supported color attachment count, or zero to retain the reported count.</summary>
    public int MaxColorAttachments { get; init; }
    /// <summary>Maximum texture sample count, or zero to retain the reported count.</summary>
    public uint MaxTextureSampleCount { get; init; }
    /// <summary>Whether BC texture compression may be exposed.</summary>
    public bool SupportsTextureCompressionBc { get; init; }
    /// <summary>Whether out-of-pass texture clearing may be exposed.</summary>
    public bool SupportsOutOfPassTextureClear { get; init; }
    /// <summary>Maximum dedicated video memory, or zero to retain the reported amount.</summary>
    public ulong DedicatedVideoMemoryBytes { get; init; }
    /// <summary>Maximum quality classification for planning; does not change hardware capabilities.</summary>
    public RhiDeviceClass? MaximumDeviceClass { get; init; }

    /// <summary>Creates conservative limits suitable for exercising mobile fallback paths.</summary>
    public static RhiDeviceCapabilityLimits Mobile => new()
    {
        ShaderModelMajor = 6,
        ShaderModelMinor = 6,
        BindlessTier = 1,
        MaxTextureSampleCount = 4,
        SupportsIndirectDraw = true,
        SupportsTextureCompressionBc = true,
        DedicatedVideoMemoryBytes = 2UL * 1024 * 1024 * 1024,
        MaximumDeviceClass = RhiDeviceClass.Mobile
    };

    /// <summary>Creates limits for the baseline raster path.</summary>
    public static RhiDeviceCapabilityLimits Baseline => new()
    {
        ShaderModelMajor = 6,
        ShaderModelMinor = 0,
        MaxTextureSampleCount = 1,
        SupportsIndirectDraw = true,
        SupportsTextureCompressionBc = true
    };

    internal void Validate()
    {
        if (ShaderModelMajor < 0 || ShaderModelMinor < 0 ||
            BindlessTier < 0 || MeshShaderTier < 0 || RayTracingTier < 0 ||
            MaxColorAttachments < 0 ||
            MaximumDeviceClass is { } maximumClass &&
                (!Enum.IsDefined(maximumClass) || maximumClass == RhiDeviceClass.Software))
        {
            throw new ArgumentOutOfRangeException(nameof(RhiDeviceCapabilityLimits), "Capability ceilings cannot be negative.");
        }
    }
}
