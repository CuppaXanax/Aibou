using Aibou.Core.Hosting;
using Aibou.Rhi;
using Aibou.Surfaces;

namespace Aibou.Drawing.Gpu;

/// <summary>Provides host builder registration helpers for the GPU-accelerated 2D drawing backend.</summary>
public static class GpuDrawingHostExtensions
{
    /// <summary>
    /// Registers <see cref="GpuDrawingDevice"/> as the active <see cref="IDrawingDevice"/>
    /// and <see cref="GpuDrawingSurfaceFactory"/> as <see cref="IDrawingSurfaceFactory"/>,
    /// resolving the active <see cref="IRhiDevice"/> and <see cref="IShaderCompiler"/> from the host container.
    /// </summary>
    public static AibouHostBuilder UseGpuDrawing(this AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSingleton(sp => new GpuDrawingDevice(
            sp.GetRequiredService<IRhiDevice>(),
            sp.GetRequiredService<IShaderCompiler>()));
        builder.AddSingleton<IDrawingDevice>(sp => sp.GetRequiredService<GpuDrawingDevice>());
        builder.AddSingleton<IDrawingSurfaceFactory>(sp =>
            new GpuDrawingSurfaceFactory(sp.GetRequiredService<GpuDrawingDevice>()));
        return builder;
    }
}
