using Aibou.Core.Hosting;

namespace Aibou.World;

/// <summary>
/// Configures optional world capabilities during <see cref="EntityWorld.Initialize"/>.
/// Implementations must pre-create component tables, install removal hooks, and register per-world <see cref="IWorldSystem"/> instances before the first tick.
/// </summary>
public interface IWorldFeature
{
    /// <summary>
    /// Configures <paramref name="world"/> using services resolved from <paramref name="services"/>.
    /// </summary>
    void Configure(EntityWorld world, IAibouServiceProvider services);
}
