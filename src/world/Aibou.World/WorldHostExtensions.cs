using Aibou.Core.Hosting;

namespace Aibou.World;

public static class WorldHostExtensions
{
    public static AibouHostBuilder AddWorld(this AibouHostBuilder builder, int maxEntities = 131072, WorldSpace space = WorldSpace.Space3D)
    {
        builder.AddSubsystem(_ => new EntityWorld(maxEntities, space));
        return builder;
    }

    public static AibouHostBuilder AddWorld2D(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.Space2D);

    public static AibouHostBuilder AddWorldNonSpatial(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.None);
}
