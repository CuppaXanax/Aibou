using Aibou.Core.Hosting;

namespace Aibou.World;

/// <summary>Represents world host extensions.</summary>
public static class WorldHostExtensions
{
    /// <summary>Adds world.</summary>
    public static AibouHostBuilder AddWorld(this AibouHostBuilder builder, int maxEntities = 131072, WorldSpace space = WorldSpace.Space3D)
    {
        builder.AddSubsystem(_ => new EntityWorld(maxEntities, space));
        return builder;
    }

    /// <summary>Adds world 2D.</summary>
    public static AibouHostBuilder AddWorld2D(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.Space2D);

    /// <summary>Adds world non spatial.</summary>
    public static AibouHostBuilder AddWorldNonSpatial(this AibouHostBuilder builder, int maxEntities = 131072) =>
        builder.AddWorld(maxEntities, WorldSpace.None);
}
