using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.RHI.WebGpu;

/// <summary>
/// Registers <see cref="WebGpuRHIDevice"/> as the active <see cref="IRHIDevice"/> implementation.
/// </summary>
public static class WebGpuHostExtensions
{
    /// <summary>
    /// Registers the graphics device and its shader compiler with the host.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional graphics device configuration.</param>
    /// <returns>The configured host builder.</returns>
    public static AibouHostBuilder UseWebGpuRHI(this AibouHostBuilder builder, Action<WebGpuRHIOptions>? configure = null)
    {
        var opts = new WebGpuRHIOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSingleton(new ShaderArchiveTarget("wgsl"));
        builder.AddSingleton<IShaderCompiler>(_ => opts.ShaderCompiler ?? new PrecompiledWgslShaderCompiler());
        builder.AddSingleton<IShaderGraphEmitter>(_ => new WgslGraphEmitter());
        builder.AddSingleton<IRHIDevice>(sp => new WebGpuRHIDevice(opts, sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
