using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Effective renderer quality, feature decisions, and estimated GPU resource requirements.</summary>
public sealed class RendererQualitySelection
{
    internal RendererQualitySelection(
        RendererQualityPreset preset,
        RHIDeviceClassification device,
        ulong estimatedMemoryBytes,
        ulong estimatedBandwidthBytesPerFrame,
        ulong memoryBudgetBytes,
        ulong bandwidthBudgetBytesPerSecond,
        bool memoryBudgetMet,
        bool bandwidthBudgetMet,
        float maximumRenderScale,
        string presetSelectionReason,
        IReadOnlyList<string> unmetBudgetReasons,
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
        BandwidthBudgetBytesPerSecond = bandwidthBudgetBytesPerSecond;
        MemoryBudgetMet = memoryBudgetMet;
        BandwidthBudgetMet = bandwidthBudgetMet;
        MaximumRenderScale = maximumRenderScale;
        PresetSelectionReason = presetSelectionReason;
        UnmetBudgetReasons = unmetBudgetReasons;
        Features = features;
    }

    /// <summary>Gets the effective quality preset selected explicitly or automatically.</summary>
    public RendererQualityPreset Preset { get; }
    /// <summary>Gets the classified device and its performance estimates.</summary>
    public RHIDeviceClassification Device { get; }
    /// <summary>Gets the estimated resident bytes for the selected renderer targets and effects.</summary>
    public ulong EstimatedMemoryBytes { get; }
    /// <summary>Gets an estimate of render-target read/write traffic per frame at the selected resolution.</summary>
    public ulong EstimatedBandwidthBytesPerFrame { get; }
    /// <summary>Gets estimated render-target traffic per second at 60 frames per second.</summary>
    public ulong EstimatedBandwidthBytesPerSecond { get; }
    /// <summary>Gets the active budget, or zero when no budget is known or configured.</summary>
    public ulong MemoryBudgetBytes { get; }
    /// <summary>Gets the estimated bandwidth ceiling in bytes per second, or zero when no budget is active.</summary>
    public ulong BandwidthBudgetBytesPerSecond { get; }
    /// <summary>Gets whether the resident-memory estimate satisfies its active budget.</summary>
    public bool MemoryBudgetMet { get; }
    /// <summary>Gets whether estimated render-target traffic satisfies its active budget.</summary>
    public bool BandwidthBudgetMet { get; }
    /// <summary>Gets whether all configured or profile-derived budgets are satisfied.</summary>
    public bool BudgetsMet => MemoryBudgetMet && BandwidthBudgetMet;
    /// <summary>Gets the maximum render scale retained by quality and budget selection.</summary>
    public float MaximumRenderScale { get; }
    /// <summary>Gets why the selected preset was chosen.</summary>
    public string PresetSelectionReason { get; }
    /// <summary>Gets explanations for active budgets that could not be met at the minimum supported render resolution.</summary>
    public IReadOnlyList<string> UnmetBudgetReasons { get; }
    /// <summary>Gets the effective feature selections with support and budget reasons.</summary>
    public IReadOnlyList<RendererFeatureSelection> Features { get; }
}
