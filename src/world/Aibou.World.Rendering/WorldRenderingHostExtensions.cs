using Aibou.Core.Hosting;

namespace Aibou.World;

/// <summary>
/// Registers the world rendering bridge feature (<see cref="Systems.RenderSyncSystem"/> and <see cref="Systems.Sprite2DRenderSystem"/>) on an <see cref="AibouHostBuilder"/>.
/// </summary>
public static class WorldRenderingHostExtensions
{
    /// <summary>
    /// Enables automatic 3D and 2D rendering synchronization between <see cref="EntityWorld"/> and <see cref="Aibou.Rendering.RendererSubsystem"/>.
    /// </summary>
    public static AibouHostBuilder AddWorldRendering(this AibouHostBuilder builder)
    {
        builder.AddSingleton<IWorldFeature>(_ => new WorldRenderingFeature());
        return builder;
    }
}
