using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Aibou.World;

namespace Aibou.Benchmarks;

/// <summary>
/// Benchmarks Stations 1, 3, and 4 of the Physics Playground on Jolt Physics:
/// 1,000-crate stacked tower + pressure-plate sensor + tethered wrecking ball + high-velocity cannonball collapse.
/// </summary>
public static class PhysicsBenchmarkRunner
{
    public static void Run()
    {
        Console.WriteLine("=== Aibou Physics Playground Benchmark (Jolt 3D, Stations 1 + 3 + 4) ===");
        Console.WriteLine("Scene: 1,000 dynamic crates (10x10x10 tower) + cannonball + 5m wrecking-ball pendulum + sensor zone");

        using var host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 2048)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        var sync = new Physics3DSyncSystem(physics);
        world.AddSystem(sync);

        // Static ground floor (top surface at y = 0)
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(100, 1, 100)));

        // Station 3: Sensor trigger zone right in front of the tower
        var sensor = physics.CreateBody(RigidBody3DDesc.StaticSensorBox(new Vector3(0, 3, 7), new Vector3(3, 3, 1)));

        // Station 1: 1,000-crate tower (10 x 10 x 10 grid of 0.9m crates)
        const int nx = 10, ny = 10, nz = 10;
        for (int y = 0; y < ny; y++)
        {
            for (int z = 0; z < nz; z++)
            {
                for (int x = 0; x < nx; x++)
                {
                    Vector3 pos = new((x - nx * 0.5f + 0.5f) * 0.96f, 0.5f + y * 0.96f, (z - nz * 0.5f + 0.5f) * 0.96f);
                    var b = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.45f, 0.45f, 0.45f)));
                    var e = world.Spawn();
                    e.Position = pos;
                    e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
                }
            }
        }

        // Station 4: Wrecking ball tethered to overhead anchor swinging into the side of the tower
        var anchor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(10, 12, 0), new Vector3(0.5f, 0.5f, 0.5f)));
        var wreckingBall = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(16, 12, 0), radius: 1.2f, restitution: 0.3f));
        var wbEntity = world.Spawn("WreckingBall");
        wbEntity.Set(new RigidBody3DData(wreckingBall, BodyMotionType.Dynamic));
        physics.CreateDistanceConstraint(new DistanceConstraint3DDesc(
            anchor, wreckingBall,
            new Vector3(10, 12, 0), new Vector3(16, 12, 0),
            MinDistance: 0f, MaxDistance: 6.0f));

        // Cannonball fired through the sensor zone into the tower base
        var cannonball = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(0, 3.5f, 14f), radius: 1.0f, restitution: 0.3f));
        var cbEntity = world.Spawn("Cannonball");
        cbEntity.Set(new RigidBody3DData(cannonball, BodyMotionType.Dynamic));
        physics.SetLinearVelocity(cannonball, new Vector3(0, 0.5f, -45f));

        // Warmup 10 ticks
        for (int i = 0; i < 10; i++) host.Tick(1.0 / 60.0);

        const int frames = 180; // 3 full seconds of tower collapse!
        var stepTimes = new double[frames];
        int totalContacts = 0;
        int sensorHits = 0;
        int maxAwake = 0;
        int minSynced = int.MaxValue;

        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int f = 0; f < frames; f++)
        {
            long t0 = Stopwatch.GetTimestamp();
            host.Tick(1.0 / 60.0);
            long t1 = Stopwatch.GetTimestamp();

            stepTimes[f] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            if (physics.ActiveBodyCount > maxAwake) maxAwake = physics.ActiveBodyCount;
            if (sync.LastSyncedBodyCount < minSynced) minSynced = sync.LastSyncedBodyCount;

            while (physics.TryDequeueContactEvent(out var evt))
            {
                totalContacts++;
                if (evt.IsSensor && (evt.BodyA == sensor || evt.BodyB == sensor)) sensorHits++;
            }
        }
        long procAlloc = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        Array.Sort(stepTimes);
        double avgMs = stepTimes.Average();
        double p50Ms = stepTimes[frames / 2];
        double p99Ms = stepTimes[(int)(frames * 0.99)];

        Console.WriteLine($"Bodies       : {physics.BodyCount} total ({maxAwake} peak awake, {physics.ActiveBodyCount} awake at t=3s, {sync.LastSyncedBodyCount} synced last tick)");
        Console.WriteLine($"Constraints  : {physics.ConstraintCount} active distance joint(s)");
        Console.WriteLine($"Contacts     : {totalContacts:N0} events drained from FixedRingQueue ({sensorHits} sensor trigger events)");
        Console.WriteLine($"Step Time    : avg={avgMs:F2} ms | p50={p50Ms:F2} ms | p99={p99Ms:F2} ms (effective {1000.0 / avgMs:F0} Hz)");
        Console.WriteLine($"Proc Alloc   : {procAlloc:N0} B across {frames} frames ({procAlloc / frames} B/frame)");
    }
}
