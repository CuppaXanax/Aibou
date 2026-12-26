namespace Aibou.Rhi;

/// <summary>Capability class and conservative memory/bandwidth estimates for an RHI device.</summary>
public readonly record struct RhiDeviceClassification(
    RhiDeviceClass DeviceClass,
    ulong RecommendedGpuMemoryBudgetBytes,
    ulong EstimatedMemoryBandwidthBytesPerSecond,
    bool MemoryEstimateIsHeuristic)
{
    /// <summary>Classifies reported device capabilities without inferring support for unreported features.</summary>
    public static RhiDeviceClassification From(RhiDeviceCapabilities capabilities)
    {
        if (capabilities.IsSoftwareAdapter)
        {
            return new(RhiDeviceClass.Software, 256UL * 1024 * 1024, 4UL * 1024 * 1024 * 1024, true);
        }

        ulong memory = capabilities.DedicatedVideoMemoryBytes;
        RhiDeviceClass deviceClass = capabilities.MemoryTopology switch
        {
            RhiMemoryTopology.Unified when memory > 0 && memory <= 4UL * 1024 * 1024 * 1024
                => RhiDeviceClass.Mobile,
            RhiMemoryTopology.Unified => RhiDeviceClass.Integrated,
            RhiMemoryTopology.Discrete when memory > 0 && memory < 8UL * 1024 * 1024 * 1024
                => RhiDeviceClass.Discrete,
            RhiMemoryTopology.Discrete when memory >= 8UL * 1024 * 1024 * 1024 => RhiDeviceClass.HighPerformance,
            _ => RhiDeviceClass.Unknown
        };

        if (capabilities.MaximumClassification is { } maximum &&
            deviceClass != RhiDeviceClass.Unknown &&
            ClassRank(deviceClass) > ClassRank(maximum))
        {
            deviceClass = maximum;
        }

        ulong budget = memory == 0
            ? deviceClass == RhiDeviceClass.Unknown ? 0 : 512UL * 1024 * 1024
            : capabilities.MemoryTopology == RhiMemoryTopology.Discrete
                ? memory - memory / 4
                : memory / 4;
        ulong classBudgetCeiling = deviceClass switch
        {
            RhiDeviceClass.Mobile => 512UL * 1024 * 1024,
            RhiDeviceClass.Integrated => 2UL * 1024 * 1024 * 1024,
            RhiDeviceClass.Discrete => 4UL * 1024 * 1024 * 1024,
            _ => ulong.MaxValue
        };
        budget = System.Math.Min(budget, classBudgetCeiling);
        ulong bandwidth = deviceClass switch
        {
            RhiDeviceClass.Mobile => 24UL * 1024 * 1024 * 1024,
            RhiDeviceClass.Integrated => 48UL * 1024 * 1024 * 1024,
            RhiDeviceClass.Discrete => 96UL * 1024 * 1024 * 1024,
            RhiDeviceClass.HighPerformance => 224UL * 1024 * 1024 * 1024,
            _ => 0
        };
        return new(deviceClass, budget, bandwidth, budget != 0 || bandwidth != 0);
    }

    private static int ClassRank(RhiDeviceClass value) => value switch
    {
        RhiDeviceClass.Unknown => 0,
        RhiDeviceClass.Mobile => 1,
        RhiDeviceClass.Integrated => 2,
        RhiDeviceClass.Discrete => 3,
        RhiDeviceClass.HighPerformance => 4,
        RhiDeviceClass.Software => -1,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
