using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

public static class RendererHostExtensions
{
    public static AibouHostBuilder AddRenderer(this AibouHostBuilder builder, Action<RendererOptions>? configure = null)
    {
        var opts = new RendererOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSubsystem(sp => new RendererSubsystem(
            opts,
            sp.GetRequiredService<IRhiDevice>(),
            sp.GetRequiredService<IShaderCompiler>(),
            sp.GetRequiredService<IContentManager>(),
            sp.GetService<IDeformationProvider>()));
        return builder;
    }

    public static AibouHostBuilder AddRenderPass<TPass>(this AibouHostBuilder builder, Func<IAibouServiceProvider, TPass> factory)
        where TPass : class, IRenderPass
    {
        builder.AddSingleton<IRenderPass>(factory);
        return builder;
    }
}
