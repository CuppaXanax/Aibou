using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.RHI.Vulkan;

/// <summary>Host registration helpers for the Vulkan backend.</summary>
public static class VulkanHostExtensions
{
    /// <summary>Registers a Vulkan RHI device and its default DXC SPIR-V compiler.</summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional Vulkan device configuration.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UseVulkanRHI(this AibouHostBuilder builder, Action<VulkanRHIOptions>? configure = null) =>
        UseVulkanRHI(builder, configure is null ? null : (options, _) => configure(options));

    /// <summary>Registers a Vulkan RHI device with service-aware configuration (for platform WSI extensions and surfaces).</summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional Vulkan device configuration receiving the service provider.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UseVulkanRHI(this AibouHostBuilder builder, Action<VulkanRHIOptions, IAibouServiceProvider>? configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSingleton(sp =>
        {
            VulkanRHIOptions options = new();
            configure?.Invoke(options, sp);
            if (sp.GetService<AibouRunOptions>()?.SoftwareAdapter == true)
            {
                options.AdapterPreference = RHIAdapterPreference.Software;
            }
            return options;
        });
        builder.AddSingleton(new ShaderArchiveTarget("spirv"));
        builder.AddSingleton<IShaderCompiler>(sp =>
            sp.GetRequiredService<VulkanRHIOptions>().ShaderCompiler ?? new SpirvDxcShaderCompiler());
        builder.AddSingleton<IShaderGraphEmitter>(_ => new VulkanHlslGraphEmitter());
        builder.AddSingleton<IRHIDevice>(sp =>
            new VulkanRHIDevice(sp.GetRequiredService<VulkanRHIOptions>(), sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
