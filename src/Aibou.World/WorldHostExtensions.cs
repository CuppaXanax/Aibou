using Aibou.Animation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;

namespace Aibou.World;

public static class WorldHostExtensions
{
    public static AibouHostBuilder AddWorld(this AibouHostBuilder builder, int maxActors = 4096)
    {
        builder.AddSubsystem(_ => new World(maxActors));
        return builder;
    }
}
