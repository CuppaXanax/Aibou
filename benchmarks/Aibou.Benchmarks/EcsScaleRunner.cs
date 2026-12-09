using System.Diagnostics;
using System.Numerics;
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
        Console.WriteLine($"=== Aibou ECS Scaling Curve (CPU Cores={Environment.ProcessorCount}, .NET {Environment.Version}) ===");
        Console.WriteLine($"{"Entities",10} | {"Single-Thread",14} | {"ns/ent (ST)",11} | {"Multi-Thread",14} | {"ns/ent (MT)",11} | {"MT FPS",8} | {"Alloc",6}");
        Console.WriteLine(new string('-', 90));

        int[] counts = [10_000, 50_000, 100_000, 250_000, 1_000_000];
        foreach (int n in counts)
        {
            BenchmarkCount(n);
        }
    }

    private static void BenchmarkCount(int entityCount)
    {
        using var world = new Aibou.World.World(maxEntities: entityCount + 1024);
        var velTable = world.Table<Velocity>();
        for (int i = 0; i < entityCount; i++)
        {
            var e = world.Spawn();
            velTable.Set(e.Id, new Velocity { Linear = new Vector3(1.0f, 0.5f, -0.25f) });
        }

        const int warmup = 5;
        const int iters = 20;
        const float dt = 1.0f / 60.0f;

        // Warmup ST
        for (int i = 0; i < warmup; i++) StepSingleThreaded(world, velTable, dt);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) StepSingleThreaded(world, velTable, dt);
        long t1 = Stopwatch.GetTimestamp();
        long allocSt = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double stMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency / iters;

        // Warmup MT
        int workers = Environment.ProcessorCount;
        for (int i = 0; i < warmup; i++) StepMultiThreaded(world, velTable, dt, workers);

        long t2 = Stopwatch.GetTimestamp();
        for (int i = 0; i < iters; i++) StepMultiThreaded(world, velTable, dt, workers);
        long t3 = Stopwatch.GetTimestamp();
        double mtMs = (t3 - t2) * 1000.0 / Stopwatch.Frequency / iters;

        double stNs = (stMs * 1_000_000.0) / entityCount;
        double mtNs = (mtMs * 1_000_000.0) / entityCount;
        double mtFps = 1000.0 / mtMs;

        Console.WriteLine($"{entityCount,10:N0} | {stMs,11:F2} ms | {stNs,8:F1} ns | {mtMs,11:F2} ms | {mtNs,8:F1} ns | {mtFps,8:F0} | {allocSt,4} B");
    }

    private static void StepSingleThreaded(Aibou.World.World world, ComponentTable<Velocity> velTable, float dt)
    {
        var vels = velTable.Values;
        var ents = velTable.Entities;
        var transforms = world.Transforms;

        for (int i = 0; i < vels.Length; i++)
        {
            ref var node = ref transforms.GetNodeBySlotRef(ents[i].SlotIndex);
            node.Local.Position += vels[i].Linear * dt;
            node.PreviousWorldMatrix = node.WorldMatrix;
            node.WorldMatrix = node.Local.ToMatrix();
            node.Dirty = false;
        }
    }

    private static void StepMultiThreaded(Aibou.World.World world, ComponentTable<Velocity> velTable, float dt, int workers)
    {
        int total = velTable.Count;
        int chunk = (total + workers - 1) / workers;
        var transforms = world.Transforms;

        Parallel.For(0, workers, w =>
        {
            int start = w * chunk;
            int end = System.Math.Min(start + chunk, total);
            var vels = velTable.Values;
            var ents = velTable.Entities;
            for (int i = start; i < end; i++)
            {
                ref var node = ref transforms.GetNodeBySlotRef(ents[i].SlotIndex);
                node.Local.Position += vels[i].Linear * dt;
                node.PreviousWorldMatrix = node.WorldMatrix;
                node.WorldMatrix = node.Local.ToMatrix();
                node.Dirty = false;
            }
        });
    }
}
