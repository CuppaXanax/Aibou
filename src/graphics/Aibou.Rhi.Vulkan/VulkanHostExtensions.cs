using Aibou.Core.Hosting;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rhi.Vulkan;

/// <summary>Host registration helpers for the Vulkan backend.</summary>
public static class VulkanHostExtensions
{
    /// <summary>Registers a Vulkan RHI device and its default DXC SPIR-V compiler.</summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional Vulkan device configuration.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UseVulkanRhi(this AibouHostBuilder builder, Action<VulkanRhiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        VulkanRhiOptions options = new();
        configure?.Invoke(options);
        builder.AddSingleton(options);
        builder.AddSingleton<IShaderCompiler>(_ => new SpirvDxcShaderCompiler());
        builder.AddSingleton<IShaderGraphEmitter>(_ => new VulkanHlslGraphEmitter());
        builder.AddSingleton<IRhiDevice>(_ => new VulkanRhiDevice(options));
        return builder;
    }
}
