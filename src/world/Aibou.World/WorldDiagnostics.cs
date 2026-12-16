using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Aibou.World;

internal static class WorldDiagnostics
{
    private static readonly ConcurrentDictionary<long, WeakReference<EntityWorld>> Worlds = new();
    private static readonly Meter Meter = new("Aibou.World");
    private static long _nextWorldId;

    static WorldDiagnostics()
    {
        _ = Meter.CreateObservableGauge<long>(
            "aibou.world.entity.count",
            ObserveEntityCounts,
            "{entity}",
            "Active entities in each live world.");
    }

    internal static long Register(EntityWorld world)
    {
        long worldId = Interlocked.Increment(ref _nextWorldId);
        Worlds[worldId] = new WeakReference<EntityWorld>(world);
        return worldId;
    }

    internal static void Unregister(long worldId) =>
        Worlds.TryRemove(worldId, out _);

    private static IEnumerable<Measurement<long>> ObserveEntityCounts()
    {
        foreach (KeyValuePair<long, WeakReference<EntityWorld>> entry in Worlds)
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
