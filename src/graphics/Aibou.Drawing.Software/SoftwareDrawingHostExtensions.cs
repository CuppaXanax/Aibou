using Aibou.Core.Hosting;
using Aibou.Surfaces;

namespace Aibou.Drawing.Software;

/// <summary>Provides host builder registration helpers for the software 2D drawing backend.</summary>
public static class SoftwareDrawingHostExtensions
{
    /// <summary>
    /// Registers <see cref="SoftwareDrawingDevice"/> as the active <see cref="IDrawingDevice"/>
    /// and <see cref="SoftwareDrawingSurfaceFactory"/> as <see cref="IDrawingSurfaceFactory"/>.
    /// </summary>
    public static AibouHostBuilder UseSoftwareDrawing(this AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddSingleton(_ => new SoftwareDrawingDevice());
        builder.AddSingleton<IDrawingDevice>(sp => sp.GetRequiredService<SoftwareDrawingDevice>());
        builder.AddSingleton<IDrawingSurfaceFactory>(sp =>
            new SoftwareDrawingSurfaceFactory(sp.GetRequiredService<SoftwareDrawingDevice>()));
        return builder;
    }
}
