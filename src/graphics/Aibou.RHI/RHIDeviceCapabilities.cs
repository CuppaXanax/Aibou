using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Describes hardware and feature capabilities of an RHI graphics device.</summary>
/// <param name="AdapterName">The graphics adapter display name.</param>
/// <param name="DedicatedVideoMemoryBytes">The dedicated video memory in bytes.</param>
/// <param name="IsSoftwareAdapter">Whether the adapter is a software rasterizer.</param>
/// <param name="ShaderModelMajor">The supported major shader model version.</param>
/// <param name="ShaderModelMinor">The supported minor shader model version.</param>
/// <param name="BindlessTier">The supported bindless resource tier.</param>
/// <param name="MeshShaderTier">The supported mesh shader tier.</param>
/// <param name="RayTracingTier">The supported ray tracing tier.</param>
/// <param name="SupportsIndirectDraw">Whether GPU-driven indirect draw is supported.</param>
/// <param name="SupportsWaveOps">Whether shader wave/subgroup operations are supported.</param>
public readonly record struct RHIDeviceCapabilities(
    string AdapterName,
    ulong DedicatedVideoMemoryBytes,
    bool IsSoftwareAdapter,
    int ShaderModelMajor,
    int ShaderModelMinor,
    int BindlessTier,
    int MeshShaderTier,
    int RayTracingTier,
    bool SupportsIndirectDraw,
    bool SupportsWaveOps)
{
    /// <summary>Maximum simultaneous color attachments for pipelines and render-target binding, excluding depth. Zero means unspecified.</summary>
    public int MaxColorAttachments { get; init; }

    /// <summary>Maximum supported color/depth attachment sample count. Defaults to 1 when not reported.</summary>
    public uint MaxTextureSampleCount { get; init; } = 1;

    /// <summary>Gets the typed shader target selected for this device.</summary>
    public RHIShaderTarget ShaderTarget { get; init; }

    /// <summary>Gets whether the device can sample BC-compressed texture formats.</summary>
    public bool SupportsTextureCompressionBc { get; init; }

    /// <summary>Gets whether command lists can clear a texture without binding it as an active render target.</summary>
    public bool SupportsOutOfPassTextureClear { get; init; }

    /// <summary>Gets the host-visible/device-local memory topology reported by the backend, or <see cref="RHIMemoryTopology.Unknown"/> when unavailable.</summary>
    public RHIMemoryTopology MemoryTopology { get; init; }

    /// <summary>Optional ceiling applied only to the coarse quality classification.</summary>
    public RHIDeviceClass? MaximumClassification { get; init; }

    /// <summary>Gets a value indicating whether hardware inline ray-tracing queries and acceleration structures are supported.</summary>
    public bool SupportsRayTracing => RayTracingTier >= 1;

    /// <summary>Gets a coarse classification and conservative memory/bandwidth estimates.</summary>
    public RHIDeviceClassification Classification => RHIDeviceClassification.From(this);

    /// <summary>
    /// Restricts reported capabilities to the supplied ceilings. A limit can remove or reduce support, but can never add it.
    /// </summary>
    public RHIDeviceCapabilities Constrain(RHIDeviceCapabilityLimits limits)
    {
        limits.Validate();
        int shaderMajor = ShaderModelMajor;
        int shaderMinor = ShaderModelMinor;
        if (limits.ShaderModelMajor > 0 &&
            (shaderMajor > limits.ShaderModelMajor ||
             shaderMajor == limits.ShaderModelMajor && shaderMinor > limits.ShaderModelMinor))
        {
            shaderMajor = limits.ShaderModelMajor;
            shaderMinor = limits.ShaderModelMinor;
        }

        RHIShaderTarget target = ShaderTarget;
        if (target.IsHlsl && limits.ShaderModelMajor > 0 &&
            (ShaderModelMajor > limits.ShaderModelMajor ||
             ShaderModelMajor == limits.ShaderModelMajor && ShaderModelMinor > limits.ShaderModelMinor))
        {
            target = new RHIShaderTarget(RHIShaderLanguage.Hlsl, $"{shaderMajor}_{shaderMinor}");
        }

        return this with
        {
            DedicatedVideoMemoryBytes = Limit(DedicatedVideoMemoryBytes, limits.DedicatedVideoMemoryBytes),
            ShaderModelMajor = shaderMajor,
            ShaderModelMinor = shaderMinor,
            BindlessTier = System.Math.Min(BindlessTier, limits.BindlessTier),
            MeshShaderTier = System.Math.Min(MeshShaderTier, limits.MeshShaderTier),
            RayTracingTier = System.Math.Min(RayTracingTier, limits.RayTracingTier),
            SupportsIndirectDraw = SupportsIndirectDraw && limits.SupportsIndirectDraw,
            SupportsWaveOps = SupportsWaveOps && limits.SupportsWaveOps,
            MaxColorAttachments = Limit(MaxColorAttachments, limits.MaxColorAttachments),
            MaxTextureSampleCount = Limit(MaxTextureSampleCount, limits.MaxTextureSampleCount),
            SupportsTextureCompressionBc = SupportsTextureCompressionBc && limits.SupportsTextureCompressionBc,
            SupportsOutOfPassTextureClear = SupportsOutOfPassTextureClear && limits.SupportsOutOfPassTextureClear,
            MaximumClassification = LowerClassCeiling(MaximumClassification, limits.MaximumDeviceClass),
            ShaderTarget = target
        };
    }

    private static RHIDeviceClass? LowerClassCeiling(RHIDeviceClass? current, RHIDeviceClass? requested)
    {
        if (requested is null)
        {
            return current;
        }
        if (!Enum.IsDefined(requested.Value) || requested == RHIDeviceClass.Software)
        {
            throw new ArgumentOutOfRangeException(nameof(requested));
        }
        if (current is null || current == RHIDeviceClass.Software)
        {
            return current == RHIDeviceClass.Software ? current : requested;
        }
        return ClassRank(current.Value) <= ClassRank(requested.Value) ? current : requested;
    }

    private static int ClassRank(RHIDeviceClass value) => value switch
    {
        RHIDeviceClass.Unknown => 0,
        RHIDeviceClass.Mobile => 1,
        RHIDeviceClass.Integrated => 2,
        RHIDeviceClass.Discrete => 3,
        RHIDeviceClass.HighPerformance => 4,
        RHIDeviceClass.Software => -1,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static int Limit(int actual, int maximum) => maximum > 0 ? System.Math.Min(actual, maximum) : actual;
    private static uint Limit(uint actual, uint maximum) => maximum > 0 ? System.Math.Min(actual, maximum) : actual;
    private static ulong Limit(ulong actual, ulong maximum) => maximum > 0 ? System.Math.Min(actual, maximum) : actual;
}
