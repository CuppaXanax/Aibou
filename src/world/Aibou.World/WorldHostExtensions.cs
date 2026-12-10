using Aibou.Core.Hosting;

namespace Aibou.World;

public static class WorldHostExtensions
{
    public static AibouHostBuilder AddWorld(this AibouHostBuilder builder, int maxEntities = 131072)
    {
        builder.AddSubsystem(_ => new EntityWorld(maxEntities));
        return builder;
    }
}
