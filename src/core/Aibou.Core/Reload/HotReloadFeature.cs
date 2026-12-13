using System.Diagnostics.CodeAnalysis;

namespace Aibou.Core.Reload;

/// <summary>
/// Exposes the runtime and trimming feature switch that controls whether hot reload tracking is enabled.
/// </summary>
public static class HotReloadFeature
{
    /// <summary>
    /// Gets a value indicating whether hot reload support is enabled for the current process.
    /// </summary>
    [FeatureSwitchDefinition("Aibou.HotReload.IsSupported")]
    public static bool IsSupported =>
        AppContext.TryGetSwitch("Aibou.HotReload.IsSupported", out bool isSupported) ? isSupported : true;
}
