using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Aibou.World;

namespace Aibou.Benchmarks;

/// <summary>
/// Benchmarks 4 AAA Jolt 3D Physics scenarios:
/// 1. 1,000-crate tower collapse + cannonball + tethered wrecking ball + sensor
/// 2. 65,536-triangle concave terrain mesh + 400 dynamic convex-hull rocks
/// 3. 30 articulated 10-body ragdolls (300 dynamic capsules + 270 SwingTwist joints) tumbling down stairs
/// 4. 15 soft-body cloth sheets (16x16 = 3,840 XPBD vertices) colliding with dynamic spheres
/// </summary>
public static class PhysicsBenchmarkRunner
{
    public static void Run()
    {
        Console.WriteLine("=== Aibou AAA Physics Stress Suite (Jolt 3D, ARM64) ===");
        Console.WriteLine($"{"Scenario",-46} | {"Bodies",6} | {"Joints",6} | {"Avg ms",7} | {"p99 ms",7} | {"Hz",6} | {"Alloc/f",7}");
        Console.WriteLine(new string('-', 102));

        RunCrateTowerCollapse();
        RunTerrainAndConvexHulls();
        RunRagdollStaircase();
        RunSoftBodyClothSheets();
    }

    private static void RunCrateTowerCollapse()
    {
        using var host = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().AddWorld(2048).Build();
        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(100, 1, 100)));
        physics.CreateBody(RigidBody3DDesc.StaticSensorBox(new Vector3(0, 3, 7), new Vector3(3, 3, 1)));

        for (int y = 0; y < 10; y++)
        for (int z = 0; z < 10; z++)
        for (int x = 0; x < 10; x++)
        {
            var pos = new Vector3((x - 4.5f) * 0.96f, 0.5f + y * 0.96f, (z - 4.5f) * 0.96f);
            var b = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.45f)));
            var e = world.Spawn();
            e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
        }

        var anchor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(10, 12, 0), new Vector3(0.5f)));
        var wb = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(16, 12, 0), 1.2f, 0.3f));
        physics.CreateDistanceConstraint(new DistanceConstraint3DDesc(anchor, wb, new Vector3(10, 12, 0), new Vector3(16, 12, 0), 0f, 6f));

        var cb = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(0, 3.5f, 14f), 1.0f, 0.3f));
        physics.SetLinearVelocity(cb, new Vector3(0, 0.5f, -45f));

        MeasureScenario("1. 1,000-Crate Tower + Wrecking Ball + Sensor", host, physics, 180);
    }

    private static void RunTerrainAndConvexHulls()
    {
        using var host = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().AddWorld(1024).Build();
        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // 181 x 181 vertex grid = 65,522 triangles of rolling hills/valleys
        const int grid = 181;
        var verts = new Vector3[grid * grid];
        for (int z = 0; z < grid; z++)
        for (int x = 0; x < grid; x++)
        {
            float fx = (x - grid * 0.5f) * 0.6f;
            float fz = (z - grid * 0.5f) * 0.6f;
            float fy = MathF.Sin(fx * 0.15f) * 2.2f + MathF.Cos(fz * 0.15f) * 2.2f;
            verts[z * grid + x] = new Vector3(fx, fy, fz);
        }

        var indices = new uint[(grid - 1) * (grid - 1) * 6];
        int idx = 0;
        for (int z = 0; z < grid - 1; z++)
        for (int x = 0; x < grid - 1; x++)
        {
            uint i00 = (uint)(z * grid + x);
            uint i10 = i00 + 1;
            uint i01 = i00 + grid;
            uint i11 = i01 + 1;
            indices[idx++] = i00; indices[idx++] = i01; indices[idx++] = i11;
            indices[idx++] = i00; indices[idx++] = i11; indices[idx++] = i10;
        }

        physics.CreateTriangleMeshBody(verts, indices, Vector3.Zero, Quaternion.Identity);

        // 400 irregular 10-vertex convex hull rocks dropped across the 65k-tri terrain
        Vector3[] rockPts =
        [
            new(0.0f, 0.55f, 0.0f), new(0.0f, -0.50f, 0.0f),
            new(0.50f, 0.15f, 0.35f), new(-0.45f, 0.20f, 0.40f),
            new(0.40f, -0.15f, -0.45f), new(-0.50f, -0.10f, -0.35f),
            new(0.15f, 0.30f, -0.50f), new(-0.20f, -0.35f, 0.45f),
            new(0.55f, -0.25f, 0.10f), new(-0.55f, 0.10f, -0.15f)
        ];

        for (int i = 0; i < 400; i++)
        {
            int gx = i % 20;
            int gz = i / 20;
            var pos = new Vector3((gx - 10) * 1.8f, 6.0f + (i % 5) * 1.4f, (gz - 10) * 1.8f);
            var b = physics.CreateConvexHullBody(rockPts, BodyMotionType.Dynamic, pos, Quaternion.Identity);
            var e = world.Spawn();
            e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
        }

        MeasureScenario("2. 65k-Tri Terrain + 400 Convex-Hull Rocks", host, physics, 180);
    }

    private static void RunRagdollStaircase()
    {
        using var host = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().AddWorld(1024).Build();
        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // 20-step staircase + landing floor
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(60, 1, 60)));
        for (int s = 0; s < 20; s++)
        {
            physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, s * 0.4f, -s * 0.8f), new Vector3(25, 0.2f, 0.5f)));
        }

        // Spawn 30 articulated 10-body ragdolls (300 bodies, 270 SwingTwist constraints)
        for (int r = 0; r < 30; r++)
        {
            float rx = (r % 10 - 4.5f) * 2.2f;
            float ry = 10.0f + (r / 10) * 2.5f;
            float rz = -14.0f + (r / 10) * 1.8f;

            var pelvis = SpawnLimb(world, physics, new Vector3(rx, ry, rz), 0.18f, 0.15f);
            var chest = SpawnLimb(world, physics, new Vector3(rx, ry + 0.45f, rz), 0.20f, 0.20f);
            var head = SpawnLimb(world, physics, new Vector3(rx, ry + 0.85f, rz), 0.16f, 0.08f);
            var lUpperArm = SpawnLimb(world, physics, new Vector3(rx - 0.4f, ry + 0.55f, rz), 0.10f, 0.18f);
            var lLowerArm = SpawnLimb(world, physics, new Vector3(rx - 0.75f, ry + 0.55f, rz), 0.09f, 0.18f);
            var rUpperArm = SpawnLimb(world, physics, new Vector3(rx + 0.4f, ry + 0.55f, rz), 0.10f, 0.18f);
            var rLowerArm = SpawnLimb(world, physics, new Vector3(rx + 0.75f, ry + 0.55f, rz), 0.09f, 0.18f);
            var lThigh = SpawnLimb(world, physics, new Vector3(rx - 0.18f, ry - 0.40f, rz), 0.12f, 0.20f);
            var lShin = SpawnLimb(world, physics, new Vector3(rx - 0.18f, ry - 0.85f, rz), 0.10f, 0.20f);
            var rThigh = SpawnLimb(world, physics, new Vector3(rx + 0.18f, ry - 0.40f, rz), 0.12f, 0.20f);

            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(pelvis, chest, new Vector3(rx, ry + 0.22f, rz), Vector3.UnitY));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(chest, head, new Vector3(rx, ry + 0.70f, rz), Vector3.UnitY));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(chest, lUpperArm, new Vector3(rx - 0.22f, ry + 0.55f, rz), -Vector3.UnitX));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(lUpperArm, lLowerArm, new Vector3(rx - 0.58f, ry + 0.55f, rz), -Vector3.UnitX));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(chest, rUpperArm, new Vector3(rx + 0.22f, ry + 0.55f, rz), Vector3.UnitX));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(rUpperArm, rLowerArm, new Vector3(rx + 0.58f, ry + 0.55f, rz), Vector3.UnitX));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(pelvis, lThigh, new Vector3(rx - 0.18f, ry - 0.18f, rz), -Vector3.UnitY));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(lThigh, lShin, new Vector3(rx - 0.18f, ry - 0.62f, rz), -Vector3.UnitY));
            physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(pelvis, rThigh, new Vector3(rx + 0.18f, ry - 0.18f, rz), -Vector3.UnitY));
        }

        MeasureScenario("3. 30 Ragdolls (300 limbs + 270 joints)", host, physics, 180);
    }

    private static void RunSoftBodyClothSheets()
    {
        using var host = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().AddWorld(256).Build();
        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(50, 1, 50)));

        // 15 soft-body cloth sheets (16x16 = 256 vertices each -> 3,840 XPBD vertices) + 15 spheres dropping onto them
        for (int i = 0; i < 15; i++)
        {
            float cx = (i % 5 - 2) * 5.0f;
            float cz = (i / 5 - 1) * 5.0f;
            physics.CreateSoftBodyCloth(new SoftBodyCloth3DDesc(
                new Vector3(cx, 4.0f, cz),
                GridWidth: 16,
                GridHeight: 16,
                Spacing: 0.25f,
                PinTopCorners: true,
                SolverIterations: 5));

            var sphere = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(cx, 6.5f, cz), 0.6f, 0.2f));
            var e = world.Spawn();
            e.Set(new RigidBody3DData(sphere, BodyMotionType.Dynamic));
        }

        MeasureScenario("4. 15 Soft-Body Cloths (3,840 XPBD verts)", host, physics, 180);
    }

    private static PhysicsBodyHandle SpawnLimb(Aibou.World.World world, IPhysicsWorld3D physics, Vector3 pos, float radius, float halfHeight)
    {
        var b = physics.CreateBody(new RigidBody3DDesc(ColliderShape3D.Capsule(radius, halfHeight), BodyMotionType.Dynamic, pos, Quaternion.Identity));
        var e = world.Spawn();
        e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
        return b;
    }

    private static void MeasureScenario(string label, IAibouHost host, IPhysicsWorld3D physics, int frames)
    {
        for (int i = 0; i < 10; i++) host.Tick(1.0 / 60.0);
        while (physics.TryDequeueContactEvent(out _)) { }

        var times = new double[frames];
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int f = 0; f < frames; f++)
        {
            long t0 = Stopwatch.GetTimestamp();
            host.Tick(1.0 / 60.0);
            long t1 = Stopwatch.GetTimestamp();
            times[f] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            while (physics.TryDequeueContactEvent(out _)) { }
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        Array.Sort(times);
        double avg = times.Average();
        double p99 = times[(int)(frames * 0.99)];
        Console.WriteLine($"{label,-46} | {physics.BodyCount,6} | {physics.ConstraintCount,6} | {avg,4:F2} ms | {p99,4:F2} ms | {1000.0 / avg,6:F0} | {allocDelta / frames,5} B");
    }
}
