using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Jobs;
using Aibou.World;

namespace Aibou.Benchmarks;

public static class EcsScaleRunner
{
    private struct Velocity
    {
        public Vector3 Linear;
    }

    public static void Run()
    {
        using var scheduler = new JobScheduler();
        Console.WriteLine($"=== Aibou Honest 4-Scenario ECS & Persistent JobScheduler Suite (Workers={scheduler.TotalConcurrency}, .NET {Environment.Version}) ===");
        Console.WriteLine("Note: All allocations measured PROCESS-WIDE across ALL threads via GC.GetTotalAllocatedBytes(precise: true).");
        Console.WriteLine($"{"Scenario",-46} | {"ST ms",8} | {"JobSched MT",11} | {"MT FPS",7} | {"Proc Alloc",10}");
        Console.WriteLine(new string('-', 96));

        RunSimulatedOnly(scheduler, 1_000_000);
        RunMaterializedMatrices(scheduler, 1_000_000);
        RunHierarchicalTrees(scheduler, 1_000_000);
        RunRealisticMixedWorld(scheduler);
    }

    private static void RunSimulatedOnly(JobScheduler scheduler, int count)
    {
        using var world = new EntityWorld(maxEntities: count + 64);
        var velTable = world.Table<Velocity>();
        for (int i = 0; i < count; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new Velocity { Linear = new Vector3(1f, 0.5f, -0.25f) });
        }

        const float dt = 1f / 60f;
        var transforms = world.Transforms;

        JobRangeDelegate job = (start, end, _) =>
        {
            var vels = velTable.Values;
            var ents = velTable.Entities;
            var pos = transforms.Positions;
            for (int i = start; i < end; i++)
            {
                pos[ents[i].SlotIndex] += vels[i].Linear * dt;
            }
        };

        Measure("1. 1M Simulated Only (SoA Positions)", scheduler, count, 16384, job, () => job(0, count, 0));
    }

    private static void RunMaterializedMatrices(JobScheduler scheduler, int count)
    {
        using var world = new EntityWorld(maxEntities: count + 64);
        world.Transforms.EnsureWorldMatricesAllocated(includePreviousMatrices: true);
        var velTable = world.Table<Velocity>();
        for (int i = 0; i < count; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new Velocity { Linear = new Vector3(1f, 0.5f, -0.25f) });
        }

        const float dt = 1f / 60f;
        var transforms = world.Transforms;

        JobRangeDelegate job = (start, end, _) =>
        {
            var vels = velTable.Values;
            var ents = velTable.Entities;
            var pos = transforms.Positions;
            for (int i = start; i < end; i++)
            {
                int slot = ents[i].SlotIndex;
                pos[slot] += vels[i].Linear * dt;
                transforms.MarkDirty(slot);
            }
            transforms.PropagateWorldMatricesRange(start, end);
        };

        Measure("2. 1M Materialized World + Prev Matrices", scheduler, count, 16384, job, () => job(0, count, 0));
    }

    private static void RunHierarchicalTrees(JobScheduler scheduler, int count)
    {
        // 250,000 independent 4-level hierarchies (Root -> Child -> Grandchild -> GreatGrandchild) = 1M entities
        using var world = new EntityWorld(maxEntities: count + 64);
        world.Transforms.EnsureWorldMatricesAllocated(includePreviousMatrices: false);
        var velTable = world.Table<Velocity>();

        int treeCount = count / 4;
        for (int t = 0; t < treeCount; t++)
        {
            var r = world.Spawn();
            velTable.Set(r.Id, new Velocity { Linear = new Vector3(0.5f, 0f, 0f) });
            var c1 = world.Spawn();
            c1.SetParent(r);
            c1.Position = new Vector3(0, 1, 0);
            var c2 = world.Spawn();
            c2.SetParent(c1);
            c2.Position = new Vector3(0, 1, 0);
            var c3 = world.Spawn();
            c3.SetParent(c2);
            c3.Position = new Vector3(0, 1, 0);
        }

        const float dt = 1f / 60f;
        var transforms = world.Transforms;

        JobRangeDelegate updateRoots = (start, end, _) =>
        {
            var vels = velTable.Values;
            var ents = velTable.Entities;
            var pos = transforms.Positions;
            for (int i = start; i < end; i++)
            {
                int slot = ents[i].SlotIndex;
                pos[slot] += vels[i].Linear * dt;
                transforms.MarkDirty(slot);
            }
        };

        JobRangeDelegate propagate = (start, end, _) => transforms.PropagateWorldMatricesRange(start, end);

        // Warmup
        for (int i = 0; i < 3; i++)
        {
            updateRoots(0, treeCount, 0);
            propagate(0, count, 0);
        }

        const int iters = 10;
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            updateRoots(0, treeCount, 0);
            propagate(0, count, 0);
        }
        long t1 = Stopwatch.GetTimestamp();
        double stMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency / iters;

        for (int i = 0; i < 3; i++)
        {
            scheduler.DispatchParallelFor(treeCount, 8192, updateRoots);
            scheduler.DispatchParallelFor(count, 16384, propagate);
        }

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        long t2 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            scheduler.DispatchParallelFor(treeCount, 8192, updateRoots);
            scheduler.DispatchParallelFor(count, 16384, propagate);
        }
        long t3 = Stopwatch.GetTimestamp();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double mtMs = (t3 - t2) * 1000.0 / Stopwatch.Frequency / iters;

        Console.WriteLine($"{"3. 1M Hierarchical Trees (250k x 4-deep)",-46} | {stMs,5:F2} ms | {mtMs,8:F2} ms | {1000.0 / mtMs,7:F0} | {procAlloc,8} B");
    }

    private static void RunRealisticMixedWorld(JobScheduler scheduler)
    {
        // Realistic game world: 100k simulated entities + 10k rendered materialized matrices + 2k hierarchical props
        const int simCount = 100_000;
        const int renderedCount = 10_000;
        using var world = new EntityWorld(maxEntities: simCount + 1024);
        world.Transforms.EnsureWorldMatricesAllocated(includePreviousMatrices: true);
        var velTable = world.Table<Velocity>();

        for (int i = 0; i < simCount; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new Velocity { Linear = new Vector3(1f, 0.2f, -0.5f) });
        }

        const float dt = 1f / 60f;
        var transforms = world.Transforms;

        JobRangeDelegate simJob = (start, end, _) =>
        {
            var vels = velTable.Values;
            var ents = velTable.Entities;
            var pos = transforms.Positions;
            for (int i = start; i < end; i++)
            {
                int slot = ents[i].SlotIndex;
                pos[slot] += vels[i].Linear * dt;
                if (slot < renderedCount)
                {
                    transforms.MarkDirty(slot);
                }
            }
        };

        JobRangeDelegate matJob = (start, end, _) => transforms.PropagateWorldMatricesRange(start, end);

        for (int i = 0; i < 5; i++)
        {
            simJob(0, simCount, 0);
            matJob(0, renderedCount, 0);
        }

        const int iters = 30;
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            simJob(0, simCount, 0);
            matJob(0, renderedCount, 0);
        }
        long t1 = Stopwatch.GetTimestamp();
        double stMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency / iters;

        for (int i = 0; i < 5; i++)
        {
            scheduler.DispatchParallelFor(simCount, 8192, simJob);
            scheduler.DispatchParallelFor(renderedCount, 4096, matJob); // adaptive inline!
        }

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        long t2 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            scheduler.DispatchParallelFor(simCount, 8192, simJob);
            scheduler.DispatchParallelFor(renderedCount, 4096, matJob);
        }
        long t3 = Stopwatch.GetTimestamp();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double mtMs = (t3 - t2) * 1000.0 / Stopwatch.Frequency / iters;

        Console.WriteLine($"{"4. Mixed World (100k sim + 10k mat CPU-only)",-46} | {stMs,5:F2} ms | {mtMs,8:F2} ms | {1000.0 / mtMs,7:F0} | {procAlloc,8} B");
    }

    private static void Measure(string label, JobScheduler scheduler, int count, int batch, JobRangeDelegate mtJob, Action stAction)
    {
        for (int i = 0; i < 3; i++)
        {
            stAction();
        }

        const int iters = 15;
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            stAction();
        }

        long t1 = Stopwatch.GetTimestamp();
        double stMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency / iters;

        for (int i = 0; i < 3; i++)
        {
            scheduler.DispatchParallelFor(count, batch, mtJob);
        }

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        long t2 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++)
        {
            scheduler.DispatchParallelFor(count, batch, mtJob);
        }

        long t3 = Stopwatch.GetTimestamp();
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        double mtMs = (t3 - t2) * 1000.0 / Stopwatch.Frequency / iters;

        Console.WriteLine($"{label,-46} | {stMs,5:F2} ms | {mtMs,8:F2} ms | {1000.0 / mtMs,7:F0} | {procAlloc,8} B");
    }
}
