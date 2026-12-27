using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.RHI.D3D12;

/// <summary>Host-builder extensions for registering the Direct3D 12 rendering backend.</summary>
public static class D3D12HostExtensions
{
    /// <summary>Registers the Direct3D 12 rendering hardware interface backend with the host.</summary>
    public static AibouHostBuilder UseD3D12RHI(this AibouHostBuilder builder, Action<D3D12RHIOptions>? configure = null)
    {
        var options = new D3D12RHIOptions();
        configure?.Invoke(options);
        if (!options.ShaderTarget.IsHlsl)
        {
            throw new ArgumentException("The Direct3D 12 backend requires an HLSL shader target.", nameof(configure));
        }

        builder.AddSingleton(options);
        builder.AddSingleton(new ShaderArchiveTarget("dxil"));
        builder.AddSingleton<IShaderCompiler>(_ => options.ShaderCompiler ?? new DxcShaderCompiler(defaultTarget: options.ShaderTarget));
        builder.AddSingleton<IShaderGraphEmitter>(_ => new HlslGraphEmitter());
        builder.AddSingleton<IRHIDevice>(sp =>
        {
            if (sp.GetService<AibouRunOptions>()?.SoftwareAdapter == true)
            {
                options.AdapterPreference = RHIAdapterPreference.Software;
            }

            return new D3D12RHIDevice(options, sp.GetService<MemoryBudgetTracker>());
        });
        return builder;
    }
}
