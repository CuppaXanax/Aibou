namespace Aibou.World;

/// <summary>
/// Partitions a phase's registered <see cref="IWorldSystem"/> instances into deterministic parallel execution waves based on declared <see cref="SystemAccessDescriptor"/> read/write dependencies.
/// </summary>
public static class SystemWavePlanner
{
    /// <summary>Groups systems into dependency-safe execution waves.</summary>
    public static IWorldSystem[][] BuildWaves(IReadOnlyList<IWorldSystem> systems)
    {
        if (systems.Count == 0)
        {
            return [];
        }

        var waves = new List<List<IWorldSystem>>();
        var currentWave = new List<IWorldSystem>();

        for (int i = 0; i < systems.Count; i++)
        {
            var sys = systems[i];
            if (sys.Access is null)
            {
                // System with no declared access acts as a conservative serial barrier
                if (currentWave.Count > 0)
                {
                    waves.Add(currentWave);
                    currentWave = new List<IWorldSystem>();
                }
                waves.Add([sys]);
                continue;
            }

            bool conflictsWithCurrent = false;
            for (int w = 0; w < currentWave.Count; w++)
            {
                var otherAccess = currentWave[w].Access;
                if (otherAccess is null || sys.Access.ConflictsWith(otherAccess))
                {
                    conflictsWithCurrent = true;
                    break;
                }
            }

            if (conflictsWithCurrent)
            {
                waves.Add(currentWave);
                currentWave = [sys];
            }
            else
            {
                currentWave.Add(sys);
            }
        }

        if (currentWave.Count > 0)
        {
            waves.Add(currentWave);
        }

        var result = new IWorldSystem[waves.Count][];
        for (int i = 0; i < waves.Count; i++)
        {
            result[i] = waves[i].ToArray();
        }
        return result;
    }
}
