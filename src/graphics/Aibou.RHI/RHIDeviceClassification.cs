namespace Aibou.RHI;

/// <summary>Capability class and conservative memory/bandwidth estimates for an RHI device.</summary>
public readonly record struct RHIDeviceClassification(
    RHIDeviceClass DeviceClass,
    ulong RecommendedGpuMemoryBudgetBytes,
    ulong EstimatedMemoryBandwidthBytesPerSecond,
    bool MemoryEstimateIsHeuristic)
{
    /// <summary>Classifies reported device capabilities without inferring support for unreported features.</summary>
    public static RHIDeviceClassification From(RHIDeviceCapabilities capabilities)
    {
        if (capabilities.IsSoftwareAdapter)
        {
            return new(RHIDeviceClass.Software, 256UL * 1024 * 1024, 4UL * 1024 * 1024 * 1024, true);
        }

        ulong memory = capabilities.DedicatedVideoMemoryBytes;
        RHIDeviceClass deviceClass = capabilities.MemoryTopology switch
        {
            RHIMemoryTopology.Unified when memory > 0 && memory <= 4UL * 1024 * 1024 * 1024
                => RHIDeviceClass.Mobile,
            RHIMemoryTopology.Unified => RHIDeviceClass.Integrated,
            RHIMemoryTopology.Discrete when memory > 0 && memory < 8UL * 1024 * 1024 * 1024
                => RHIDeviceClass.Discrete,
            RHIMemoryTopology.Discrete when memory >= 8UL * 1024 * 1024 * 1024 => RHIDeviceClass.HighPerformance,
            _ => RHIDeviceClass.Unknown
        };

        if (capabilities.MaximumClassification is { } maximum &&
            deviceClass != RHIDeviceClass.Unknown &&
            ClassRank(deviceClass) > ClassRank(maximum))
        {
            deviceClass = maximum;
        }

        ulong budget = memory == 0
            ? deviceClass == RHIDeviceClass.Unknown ? 0 : 512UL * 1024 * 1024
            : capabilities.MemoryTopology == RHIMemoryTopology.Discrete
                ? memory - memory / 4
                : memory / 4;
        ulong classBudgetCeiling = deviceClass switch
        {
            RHIDeviceClass.Mobile => 512UL * 1024 * 1024,
            RHIDeviceClass.Integrated => 2UL * 1024 * 1024 * 1024,
            RHIDeviceClass.Discrete => 4UL * 1024 * 1024 * 1024,
            _ => ulong.MaxValue
        };
        budget = System.Math.Min(budget, classBudgetCeiling);
        ulong bandwidth = deviceClass switch
        {
            RHIDeviceClass.Mobile => 24UL * 1024 * 1024 * 1024,
            RHIDeviceClass.Integrated => 48UL * 1024 * 1024 * 1024,
            RHIDeviceClass.Discrete => 96UL * 1024 * 1024 * 1024,
            RHIDeviceClass.HighPerformance => 224UL * 1024 * 1024 * 1024,
            _ => 0
        };
        return new(deviceClass, budget, bandwidth, budget != 0 || bandwidth != 0);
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
}
