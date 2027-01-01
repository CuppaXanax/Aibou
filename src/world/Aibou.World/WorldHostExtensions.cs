using Aibou.Core.Hosting;

namespace Aibou.World;

/// <summary>Host-builder extensions for registering spatial, 2D, or non-spatial entity worlds.</summary>
public static class WorldHostExtensions
{
    /// <summary>Registers an entity world with the requested capacity and spatial domains.</summary>
    public static AibouHostBuilder AddWorld(this AibouHostBuilder builder, int maxEntities = 131072, WorldSpace space = WorldSpace.Space3D)
    {
        builder.AddSubsystem(_ => new EntityWorld(maxEntities, space));
        builder.AddSingleton(services => services.GetRequiredService<EntityWorld>().Frames);
        builder.AddSingleton<ISessionInspector>(services => new WorldSessionInspector(services.GetRequiredService<EntityWorld>()));
        return builder;
    }

    /// <summary>Registers an entity world with 2D transform storage only.</summary>
    public static AibouHostBuilder AddWorld2D(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.Space2D);

    /// <summary>Registers an entity world without spatial transform storage.</summary>
    public static AibouHostBuilder AddWorldNonSpatial(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.None);
}
