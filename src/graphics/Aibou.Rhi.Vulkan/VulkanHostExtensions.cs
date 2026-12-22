using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rhi.Vulkan;

/// <summary>Host registration helpers for the Vulkan backend.</summary>
public static class VulkanHostExtensions
{
    /// <summary>Registers a Vulkan RHI device and its default DXC SPIR-V compiler.</summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional Vulkan device configuration.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UseVulkanRhi(this AibouHostBuilder builder, Action<VulkanRhiOptions>? configure = null) =>
        UseVulkanRhi(builder, configure is null ? null : (options, _) => configure(options));

    /// <summary>Registers a Vulkan RHI device with service-aware configuration (for platform WSI extensions and surfaces).</summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional Vulkan device configuration receiving the service provider.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UseVulkanRhi(this AibouHostBuilder builder, Action<VulkanRhiOptions, IAibouServiceProvider>? configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSingleton(sp =>
        {
            VulkanRhiOptions options = new();
            configure?.Invoke(options, sp);
            if (sp.GetService<AibouRunOptions>()?.SoftwareAdapter == true)
            {
                options.AdapterPreference = RhiAdapterPreference.Software;
            }
            return options;
        });
        builder.AddSingleton(new ShaderArchiveTarget("spirv"));
        builder.AddSingleton<IShaderCompiler>(sp =>
            sp.GetRequiredService<VulkanRhiOptions>().ShaderCompiler ?? new SpirvDxcShaderCompiler());
        builder.AddSingleton<IShaderGraphEmitter>(_ => new VulkanHlslGraphEmitter());
        builder.AddSingleton<IRhiDevice>(sp =>
            new VulkanRhiDevice(sp.GetRequiredService<VulkanRhiOptions>(), sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
