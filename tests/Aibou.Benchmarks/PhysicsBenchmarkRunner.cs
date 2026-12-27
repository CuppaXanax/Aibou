using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.RHI.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;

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

    public static void RunWindowed()
    {
        const uint width = 1280;
        const uint height = 720;

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = "Aibou Physics Playground (Jolt 3D + D3D12) | Drag Orbit, Wheel Zoom, SPACE Fire Cannonball, ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = true;
            })
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableTemporalJitter = false;
            })
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 1024)
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // Build procedural unit cube & sphere meshes in ContentManager
        var cubeMesh = content.RegisterMesh(CreateUnitCubeMesh());
        var sphereImporter = new GltfAssetImporter();
        using var glbMs = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var spherePkg = sphereImporter.ImportModelAsync("sphere.glb", glbMs).GetAwaiter().GetResult();
        var sphereMesh = content.RegisterMesh(spherePkg.Meshes[0]);

        var floorMat = content.RegisterMaterial(new AibouMaterial { Name = "Floor", Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.24f, 0.27f, 0.32f, 1f) }, Scalars = { [MaterialParameterNames.Roughness] = 0.85f } });
        var crateMats = new[]
        {
            content.RegisterMaterial(new AibouMaterial { Name = "CrateGold", Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.92f, 0.70f, 0.30f, 1f) }, Scalars = { [MaterialParameterNames.Metallic] = 0.2f, [MaterialParameterNames.Roughness] = 0.45f } }),
            content.RegisterMaterial(new AibouMaterial { Name = "CrateCoral", Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.88f, 0.40f, 0.35f, 1f) }, Scalars = { [MaterialParameterNames.Metallic] = 0.1f, [MaterialParameterNames.Roughness] = 0.55f } }),
            content.RegisterMaterial(new AibouMaterial { Name = "CrateTeal", Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.28f, 0.72f, 0.78f, 1f) }, Scalars = { [MaterialParameterNames.Metallic] = 0.2f, [MaterialParameterNames.Roughness] = 0.40f } })
        };
        var ballMat = content.RegisterMaterial(new AibouMaterial { Name = "Cannonball", Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.22f, 0.25f, 1f) }, Scalars = { [MaterialParameterNames.Metallic] = 0.75f, [MaterialParameterNames.Roughness] = 0.25f } });

        // Helper to wrap mesh + material into a 1-primitive AibouModel handle via RendererScene directly
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Static floor (visual + Jolt collider)
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(50, 1, 50)));
        renderer.Scene.AddInstance(cubeMesh, floorMat, Matrix4x4.CreateScale(100f, 2f, 100f) * Matrix4x4.CreateTranslation(0, -1, 0));

        // Track physics entities -> RenderScene instance IDs for real-time visual sync
        var visualBodies = new List<(Entity Entity, uint RenderId, Vector3 VisualScale)>();

        void SpawnVisualBox(Vector3 pos, Vector3 halfExtents, AssetHandle<AibouMaterial> mat)
        {
            var body = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, halfExtents, restitution: 0.15f, friction: 0.6f));
            var e = world.Spawn();
            e.Position = pos;
            e.Set(new RigidBody3DData(body, BodyMotionType.Dynamic));
            var scale = halfExtents * 2f;
            uint rid = renderer.Scene.AddInstance(cubeMesh, mat, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(pos), lodBias: 0.0f);
            visualBodies.Add((e, rid, scale));
        }

        PhysicsBodyHandle SpawnVisualSphere(Vector3 pos, float radius, AssetHandle<AibouMaterial> mat)
        {
            var body = physics.CreateBody(RigidBody3DDesc.DynamicSphere(pos, radius, restitution: 0.35f));
            var e = world.Spawn();
            e.Position = pos;
            e.Set(new RigidBody3DData(body, BodyMotionType.Dynamic));
            // Sample sphere has radius 0.75, so scale by radius / 0.75
            var scale = new Vector3(radius / 0.75f);
            uint rid = renderer.Scene.AddInstance(sphereMesh, mat, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(pos), lodBias: 0.0f);
            visualBodies.Add((e, rid, scale));
            return body;
        }

        // 160-crate tower (4 x 10 x 4)
        for (int y = 0; y < 10; y++)
        {
            for (int z = 0; z < 4; z++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var pos = new Vector3((x - 1.5f) * 1.02f, 0.5f + y * 1.02f, (z - 1.5f) * 1.02f);
                    SpawnVisualBox(pos, new Vector3(0.48f), crateMats[(x + y + z) % crateMats.Length]);
                }
            }
        }

        // Tethered wrecking ball swinging into the tower!
        var anchorPos = new Vector3(4.5f, 11.5f, 0f);
        var anchor = physics.CreateBody(RigidBody3DDesc.StaticBox(anchorPos, new Vector3(0.3f)));
        renderer.Scene.AddInstance(cubeMesh, ballMat, Matrix4x4.CreateScale(0.6f) * Matrix4x4.CreateTranslation(anchorPos));
        var wbStart = new Vector3(11.0f, 11.5f, 0f);
        var wb = SpawnVisualSphere(wbStart, radius: 1.15f, ballMat);
        physics.CreateDistanceConstraint(new DistanceConstraint3DDesc(anchor, wb, anchorPos, wbStart, MinDistance: 0f, MaxDistance: 6.5f));

        var cam = world.Spawn("MainCam");
        var target = new Vector3(0f, 4.0f, 0f);
        cam.Set(CameraData.CreatePrimary(target));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        float yaw = 0.55f, pitch = 0.25f, dist = 18.0f;
        bool userInteracted = false;

        Console.WriteLine("Live Physics Playground window running (press SPACE to fire cannonballs)...");
        host.RunWithWindow(dt =>
        {
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape))
            {
                platform.Window.Dispose();
            }

            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -0.3f, 1.2f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 0.8f, 6.0f, 40.0f);
            }
            if (!userInteracted)
            {
                yaw += (float)dt * 0.25f;
            }

            Vector3 camPos = target + new Vector3(
                MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                MathF.Sin(pitch) * dist,
                MathF.Cos(yaw) * MathF.Cos(pitch) * dist);
            cam.Position = camPos;

            if (input.WasKeyPressed(KeyCode.Space) && visualBodies.Count < 240)
            {
                Vector3 aimDir = Vector3.Normalize(target - camPos);
                var shot = SpawnVisualSphere(camPos + aimDir * 2.5f, radius: 0.85f, ballMat);
                physics.SetLinearVelocity(shot, aimDir * 36.0f);
            }

            // Sync Jolt physics transforms -> RenderScene instances
            for (int i = 0; i < visualBodies.Count; i++)
            {
                var (ent, rid, sc) = visualBodies[i];
                var m = Matrix4x4.CreateScale(sc) * Matrix4x4.CreateFromQuaternion(ent.Rotation) * Matrix4x4.CreateTranslation(ent.Position);
                renderer.Scene.UpdateTransform(rid, m);
            }
        });
    }

    private static AibouMesh CreateUnitCubeMesh()
    {
        var verts = new List<AibouVertex>(24);
        var indices = new List<uint>(36);

        void AddFace(Vector3 n, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            uint b = (uint)verts.Count;
            verts.Add(new AibouVertex { Position = p0, Normal = n, TexCoord = new(0, 0), Tangent = new(1, 0, 0, 1), BoneWeights = new(1, 0, 0, 0) });
            verts.Add(new AibouVertex { Position = p1, Normal = n, TexCoord = new(1, 0), Tangent = new(1, 0, 0, 1), BoneWeights = new(1, 0, 0, 0) });
            verts.Add(new AibouVertex { Position = p2, Normal = n, TexCoord = new(1, 1), Tangent = new(1, 0, 0, 1), BoneWeights = new(1, 0, 0, 0) });
            verts.Add(new AibouVertex { Position = p3, Normal = n, TexCoord = new(0, 1), Tangent = new(1, 0, 0, 1), BoneWeights = new(1, 0, 0, 0) });
            indices.Add(b);
            indices.Add(b + 1);
            indices.Add(b + 2);
            indices.Add(b);
            indices.Add(b + 2);
            indices.Add(b + 3);
        }

        const float h = 0.5f;
        AddFace(Vector3.UnitZ, new(-h, -h, h), new(h, -h, h), new(h, h, h), new(-h, h, h));
        AddFace(-Vector3.UnitZ, new(h, -h, -h), new(-h, -h, -h), new(-h, h, -h), new(h, h, -h));
        AddFace(Vector3.UnitY, new(-h, h, h), new(h, h, h), new(h, h, -h), new(-h, h, -h));
        AddFace(-Vector3.UnitY, new(-h, -h, -h), new(h, -h, -h), new(h, -h, h), new(-h, -h, h));
        AddFace(Vector3.UnitX, new(h, -h, h), new(h, -h, -h), new(h, h, -h), new(h, h, h));
        AddFace(-Vector3.UnitX, new(-h, -h, -h), new(-h, -h, h), new(-h, h, h), new(-h, h, -h));

        return GeometryPreprocessor.BuildLodsAndMeshlets("UnitCube", verts.ToArray(), indices.ToArray());
    }

    private static void RunCrateTowerCollapse()
    {
        using var host = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().AddWorld(2048).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(100, 1, 100)));
        physics.CreateBody(RigidBody3DDesc.StaticSensorBox(new Vector3(0, 3, 7), new Vector3(3, 3, 1)));

        for (int y = 0; y < 10; y++)
        {
            for (int z = 0; z < 10; z++)
            {
                for (int x = 0; x < 10; x++)
                {
                    var pos = new Vector3((x - 4.5f) * 0.96f, 0.5f + y * 0.96f, (z - 4.5f) * 0.96f);
                    var b = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.45f)));
                    var e = world.Spawn();
                    e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
                }
            }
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
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // 181 x 181 vertex grid = 65,522 triangles of rolling hills/valleys
        const int grid = 181;
        var verts = new Vector3[grid * grid];
        for (int z = 0; z < grid; z++)
        {
            for (int x = 0; x < grid; x++)
            {
                float fx = (x - grid * 0.5f) * 0.6f;
                float fz = (z - grid * 0.5f) * 0.6f;
                float fy = MathF.Sin(fx * 0.15f) * 2.2f + MathF.Cos(fz * 0.15f) * 2.2f;
                verts[z * grid + x] = new Vector3(fx, fy, fz);
            }
        }

        var indices = new uint[(grid - 1) * (grid - 1) * 6];
        int idx = 0;
        for (int z = 0; z < grid - 1; z++)
        {
            for (int x = 0; x < grid - 1; x++)
            {
                uint i00 = (uint)(z * grid + x);
                uint i10 = i00 + 1;
                uint i01 = i00 + grid;
                uint i11 = i01 + 1;
                indices[idx++] = i00;
                indices[idx++] = i01;
                indices[idx++] = i11;
                indices[idx++] = i00;
                indices[idx++] = i11;
                indices[idx++] = i10;
            }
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
        var world = host.Services.GetRequiredService<EntityWorld>();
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
        var world = host.Services.GetRequiredService<EntityWorld>();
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

    private static PhysicsBodyHandle SpawnLimb(EntityWorld world, IPhysicsWorld3D physics, Vector3 pos, float radius, float halfHeight)
    {
        var b = physics.CreateBody(new RigidBody3DDesc(ColliderShape3D.Capsule(radius, halfHeight), BodyMotionType.Dynamic, pos, Quaternion.Identity));
        var e = world.Spawn();
        e.Set(new RigidBody3DData(b, BodyMotionType.Dynamic));
        return b;
    }

    private static void MeasureScenario(string label, IAibouHost host, IPhysicsWorld3D physics, int frames)
    {
        for (int i = 0; i < 10; i++)
        {
            host.Tick(1.0 / 60.0);
        }

        while (physics.TryDequeueContactEvent(out _))
        { }

        var times = new double[frames];
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int f = 0; f < frames; f++)
        {
            long t0 = Stopwatch.GetTimestamp();
            host.Tick(1.0 / 60.0);
            long t1 = Stopwatch.GetTimestamp();
            times[f] = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            while (physics.TryDequeueContactEvent(out _))
            { }
        }
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        Array.Sort(times);
        double avg = times.Average();
        double p99 = times[(int)(frames * 0.99)];
        Console.WriteLine($"{label,-46} | {physics.BodyCount,6} | {physics.ConstraintCount,6} | {avg,4:F2} ms | {p99,4:F2} ms | {1000.0 / avg,6:F0} | {allocDelta / frames,5} B");
    }
}
