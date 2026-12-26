using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>Effective renderer quality, feature decisions, and estimated GPU resource requirements.</summary>
public sealed class RendererQualitySelection
{
    internal RendererQualitySelection(
        RendererQualityPreset preset,
        RhiDeviceClassification device,
        ulong estimatedMemoryBytes,
        ulong estimatedBandwidthBytesPerFrame,
        ulong memoryBudgetBytes,
        IReadOnlyList<RendererFeatureSelection> features)
    {
        Preset = preset;
        Device = device;
        EstimatedMemoryBytes = estimatedMemoryBytes;
        EstimatedBandwidthBytesPerFrame = estimatedBandwidthBytesPerFrame;
        EstimatedBandwidthBytesPerSecond = estimatedBandwidthBytesPerFrame > ulong.MaxValue / 60
            ? ulong.MaxValue
            : estimatedBandwidthBytesPerFrame * 60;
        MemoryBudgetBytes = memoryBudgetBytes;
        Features = features;
    }

    /// <summary>Gets the explicitly selected quality preset.</summary>
    public RendererQualityPreset Preset { get; }
    /// <summary>Gets the classified device and its performance estimates.</summary>
    public RhiDeviceClassification Device { get; }
    /// <summary>Gets the estimated resident bytes for the selected renderer targets and effects.</summary>
    public ulong EstimatedMemoryBytes { get; }
    /// <summary>Gets an estimate of render-target read/write traffic per frame at the selected resolution.</summary>
    public ulong EstimatedBandwidthBytesPerFrame { get; }
    /// <summary>Gets estimated render-target traffic per second at 60 frames per second.</summary>
    public ulong EstimatedBandwidthBytesPerSecond { get; }
    /// <summary>Gets the active budget, or zero when no budget is known or configured.</summary>
    public ulong MemoryBudgetBytes { get; }
    /// <summary>Gets the effective feature selections with support and budget reasons.</summary>
    public IReadOnlyList<RendererFeatureSelection> Features { get; }
}
