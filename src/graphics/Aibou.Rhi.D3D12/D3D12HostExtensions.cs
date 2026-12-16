using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rhi.D3D12;

/// <summary>Represents d 3D 12h ost extensions.</summary>
public static class D3D12HostExtensions
{
    /// <summary>Performs the use d 3D 12r hi operation.</summary>
    public static AibouHostBuilder UseD3D12Rhi(this AibouHostBuilder builder, Action<D3D12RhiOptions>? configure = null)
    {
        var options = new D3D12RhiOptions();
        configure?.Invoke(options);
        if (!options.ShaderTarget.IsHlsl)
            throw new ArgumentException("The Direct3D 12 backend requires an HLSL shader target.", nameof(configure));
        builder.AddSingleton(options);
        builder.AddSingleton<IShaderCompiler>(_ => options.ShaderCompiler ?? new DxcShaderCompiler(defaultTarget: options.ShaderTarget));
        builder.AddSingleton<IShaderGraphEmitter>(_ => new HlslGraphEmitter());
        builder.AddSingleton<IRhiDevice>(sp => new D3D12RhiDevice(options, sp.GetService<MemoryBudgetTracker>()));
        return builder;
    }
}
