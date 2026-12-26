using System.Runtime.InteropServices;

namespace Aibou.Rhi;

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
public readonly record struct RhiDeviceCapabilities(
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
    public RhiShaderTarget ShaderTarget { get; init; }

    /// <summary>Gets whether the device can sample BC-compressed texture formats.</summary>
    public bool SupportsTextureCompressionBc { get; init; }

    /// <summary>Gets whether command lists can clear a texture without binding it as an active render target.</summary>
    public bool SupportsOutOfPassTextureClear { get; init; }

    /// <summary>Gets the host-visible/device-local memory topology reported by the backend, or <see cref="RhiMemoryTopology.Unknown"/> when unavailable.</summary>
    public RhiMemoryTopology MemoryTopology { get; init; }

    /// <summary>Gets a value indicating whether hardware inline ray-tracing queries and acceleration structures are supported.</summary>
    public bool SupportsRayTracing => RayTracingTier >= 1;
}
