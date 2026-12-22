using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Registers <see cref="WebGpuRhiDevice"/> as the active <see cref="IRhiDevice"/> implementation.
/// </summary>
public static class WebGpuHostExtensions
{
    /// <summary>
    /// Registers the graphics device and its shader compiler with the host.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional graphics device configuration.</param>
    /// <returns>The configured host builder.</returns>
    public static AibouHostBuilder UseWebGpuRhi(this AibouHostBuilder builder, Action<WebGpuRhiOptions>? configure = null)
    {
        var opts = new WebGpuRhiOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSingleton(new ShaderArchiveTarget("wgsl"));
        builder.AddSingleton<IShaderCompiler>(_ => opts.ShaderCompiler ?? new PrecompiledWgslShaderCompiler());
        builder.AddSingleton<IShaderGraphEmitter>(_ => new WgslGraphEmitter());
        builder.AddSingleton<IRhiDevice>(sp => new WebGpuRhiDevice(opts, sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
