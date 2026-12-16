using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;

namespace Aibou.World;

internal static class WorldDiagnostics
{
    private static readonly ConcurrentDictionary<int, WeakReference<EntityWorld>> Worlds = new();
    private static readonly Meter Meter = new("Aibou.World");

    static WorldDiagnostics()
    {
        _ = Meter.CreateObservableGauge<long>(
            "aibou.world.entity.count",
            ObserveEntityCounts,
            "{entity}",
            "Active entities in each live world.");
    }

    internal static void Register(EntityWorld world) =>
        Worlds[RuntimeHelpers.GetHashCode(world)] = new WeakReference<EntityWorld>(world);

    internal static void Unregister(EntityWorld world) =>
        Worlds.TryRemove(RuntimeHelpers.GetHashCode(world), out _);

    private static IEnumerable<Measurement<long>> ObserveEntityCounts()
    {
        foreach (KeyValuePair<int, WeakReference<EntityWorld>> entry in Worlds)
        {
            if (entry.Value.TryGetTarget(out EntityWorld? world))
            {
                yield return new Measurement<long>(
                    world.EntityCount,
                    new KeyValuePair<string, object?>("world.id", entry.Key));
            }
            else
            {
                Worlds.TryRemove(entry.Key, out _);
            }
        }
    }
}
