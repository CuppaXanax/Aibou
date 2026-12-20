using System.Diagnostics.CodeAnalysis;

namespace Aibou.Core.Reload;

/// <summary>
/// Exposes the runtime and trimming feature switch that controls whether hot reload tracking is enabled.
/// </summary>
public static class HotReloadFeature
{
    private const string SupportSwitch = "Aibou.HotReload.IsSupported";

    /// <summary>
    /// Gets a value indicating whether hot reload support is enabled for the current process.
    /// </summary>
    [FeatureSwitchDefinition(SupportSwitch)]
    public static bool IsSupported =>
        AppContext.TryGetSwitch(SupportSwitch, out bool isSupported) ? isSupported : true;
}
