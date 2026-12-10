using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Registers <see cref="WebGpuRhiDevice"/> as the active <see cref="IRhiDevice"/> implementation.
/// </summary>
public static class WebGpuHostExtensions
{
    public static AibouHostBuilder UseWebGpuRhi(this AibouHostBuilder builder, Action<WebGpuRhiOptions>? configure = null)
    {
        var opts = new WebGpuRhiOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSingleton<IRhiDevice>(sp => new WebGpuRhiDevice(opts, sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
