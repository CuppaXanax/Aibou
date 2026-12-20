using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.World;

namespace Aibou.Benchmarks;

internal static class WorldPhaseBenchmark
{
    private const int EntityCount = 100_000;
    private const int WarmupFrames = 32;
    private const int SampleFrames = 256;
    private const float DeltaTime = 1f / 60;
    private const int WorkerCount = 3;

    private struct Sparks;
    private struct Debris;
    private struct Particle<T> where T : unmanaged
    {
        public Vector3 Position;
        public Vector3 Velocity;
    }

    private sealed class Integrate<T>(int steps) : IWorldSystem where T : unmanaged
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Write<Particle<T>>();

        public void Execute(EntityWorld world, float deltaTime)
        {
            var particles = world.Table<Particle<T>>().Values;
            float step = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                foreach (ref var particle in particles)
                {
                    particle.Velocity -= particle.Position * step;
                    particle.Position += particle.Velocity * step;
                }
            }
        }
    }

    internal static void Run()
    {
        using var serial = CreateHost(false);
        using var parallel = CreateHost(true);
        var reference = serial.Services.GetRequiredService<EntityWorld>();
        var candidate = parallel.Services.GetRequiredService<EntityWorld>();
        Console.WriteLine($"World PrePhysics: {EntityCount} entities, two independent chains, {WorkerCount} workers, {SampleFrames} frames");
        Measure(reference, "serial");
        Measure(candidate, "scheduled");
        Verify<Sparks>(reference, candidate);
        Verify<Debris>(reference, candidate);
    }

    private static IAibouHost CreateHost(bool scheduled)
    {
        var builder = AibouHostBuilder.Create();
        if (scheduled)
        {
            builder.AddJobScheduler(workerCount: WorkerCount);
        }
        var host = builder.AddWorld(maxEntities: EntityCount).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var sparks = world.Table<Particle<Sparks>>();
        var debris = world.Table<Particle<Debris>>();
        for (int i = 0; i < EntityCount; i++)
        {
            var id = world.Spawn().Id;
            var velocity = new Vector3(i + 1, -1, 1);
            sparks.Set(id, new Particle<Sparks> { Velocity = velocity });
            debris.Set(id, new Particle<Debris> { Velocity = -velocity });
        }
        // An unnecessary wave barrier serializes the two expensive stages.
        const int substeps = 8;
        world.AddSystem(new Integrate<Sparks>(1));
        world.AddSystem(new Integrate<Debris>(substeps));
        world.AddSystem(new Integrate<Sparks>(substeps));
        world.AddSystem(new Integrate<Debris>(1));
        return host;
    }

    private static void Measure(EntityWorld world, string label)
    {
        var samples = new double[SampleFrames];
        for (int i = 0; i < WarmupFrames; i++)
        {
            world.BeginFrame(DeltaTime);
        }

        long before = GC.GetTotalAllocatedBytes(precise: true);
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            world.BeginFrame(DeltaTime);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Array.Sort(samples);
        double Percentile(double p) => samples[(int)Math.Ceiling(samples.Length * p) - 1];
        Console.WriteLine($"{label}: p50 {Percentile(.50):F3} ms, p95 {Percentile(.95):F3} ms, p99 {Percentile(.99):F3} ms, {allocated} B process-wide");
    }

    private static void Verify<T>(EntityWorld reference, EntityWorld candidate) where T : unmanaged
    {
        var expected = reference.Table<Particle<T>>().Values;
        var actual = candidate.Table<Particle<T>>().Values;
        for (int i = 0; i < EntityCount; i++)
        {
            if (actual[i].Position != expected[i].Position || actual[i].Velocity != expected[i].Velocity)
            {
                throw new InvalidOperationException($"Scheduled {typeof(T).Name} diverged from serial at index {i}.");
            }
        }
    }
}
