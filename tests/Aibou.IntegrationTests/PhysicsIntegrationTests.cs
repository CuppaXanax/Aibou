using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.Plugin.Box2D;
using Aibou.Plugin.Jolt;
using Aibou.World;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class PhysicsIntegrationTests
{
    [Fact]
    public void JoltPhysicsPlugin_Simulates3DGravityCollisionAndRaycastInWorld()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 128)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // Static floor at y = -1 (top surface at y = 0)
        var floorBody = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(50, 1, 50)));
        var floorEntity = world.Spawn("Floor");
        floorEntity.Set(new RigidBody3DData(floorBody, BodyMotionType.Static));

        // Dynamic sphere dropped from y = 5 with radius 0.5
        var ballBody = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(0, 5, 0), radius: 0.5f));
        var ballEntity = world.Spawn("Ball");
        ballEntity.Position = new Vector3(0, 5, 0);
        ballEntity.Set(new RigidBody3DData(ballBody, BodyMotionType.Dynamic));

        // Simulate 2 seconds (120 frames at 60 Hz)
        host.RunFrames(120, 1.0 / 60.0);

        // Ball should have fallen under gravity and come to rest near y = 0.5 on top of the floor!
        Assert.InRange(ballEntity.Position.Y, 0.35f, 1.2f);

        // Verify 3D raycast hits the static floor cleanly
        Assert.True(physics.TryRaycast(new Vector3(10, 5, 0), -Vector3.UnitY, 20f, out var hit));
        Assert.InRange(hit.Point.Y, -0.1f, 0.1f);
        Assert.Equal(floorBody, hit.Body);
    }

    [Fact]
    public void JoltPhysics_SensorTriggerImpulsesAndDistanceConstraint_WorkEndToEnd()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 256)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        var sync = new Physics3DSyncSystem(physics);
        world.AddSystem(sync);

        // Floor + Sensor trigger zone hovering at y = 2.0
        var floor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0, -1, 0), new Vector3(50, 1, 50)));
        var sensor = physics.CreateBody(RigidBody3DDesc.StaticSensorBox(new Vector3(0, 2, 0), new Vector3(2, 0.5f, 2)));

        // Dynamic crate dropped through sensor zone onto floor
        var crate = physics.CreateBody(RigidBody3DDesc.DynamicBox(new Vector3(0, 5, 0), new Vector3(0.5f, 0.5f, 0.5f)));
        var crateEntity = world.Spawn("Crate");
        crateEntity.Set(new RigidBody3DData(crate, BodyMotionType.Dynamic));

        // Station 4: Wrecking ball pendulum pinned to static ceiling anchor at (10, 10, 0) with 4m tether
        var anchor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(10, 10, 0), new Vector3(0.25f, 0.25f, 0.25f)));
        var wreckingBall = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(14, 10, 0), radius: 0.75f));
        var ballEntity = world.Spawn("WreckingBall");
        ballEntity.Set(new RigidBody3DData(wreckingBall, BodyMotionType.Dynamic));

        var tether = physics.CreateDistanceConstraint(new DistanceConstraint3DDesc(
            anchor, wreckingBall,
            new Vector3(10, 10, 0), new Vector3(14, 10, 0),
            MinDistance: 0f, MaxDistance: 4.0f));
        Assert.Equal(1, physics.ConstraintCount);

        // Impulse kick on wrecking ball
        physics.AddImpulse(wreckingBall, new Vector3(0, 0, 5f));

        bool sawSensorTrigger = false;
        bool sawFloorContact = false;
        for (int f = 0; f < 180; f++)
        {
            host.Tick(1.0 / 60.0);
            while (physics.TryDequeueContactEvent(out var evt))
            {
                if (evt.Type == ContactEventType.Added && evt.IsSensor &&
                    (evt.BodyA == sensor || evt.BodyB == sensor))
                {
                    sawSensorTrigger = true;
                }
                if (evt.Type == ContactEventType.Added && !evt.IsSensor &&
                    (evt.BodyA == floor || evt.BodyB == floor))
                {
                    sawFloorContact = true;
                }
            }
        }

        Assert.True(sawSensorTrigger, "Expected crate falling through sensor zone to emit a sensor ContactEvent3D.");
        Assert.True(sawFloorContact, "Expected crate landing on floor to emit a solid ContactEvent3D.");

        // Verify wrecking ball stayed tethered within 4m of the ceiling anchor while swinging
        float distFromAnchor = Vector3.Distance(ballEntity.Position, new Vector3(10, 10, 0));
        Assert.InRange(distFromAnchor, 3.5f, 4.35f);
        Assert.True(ballEntity.Position.Y < 9.5f, "Expected wrecking ball to swing downward under gravity.");

        physics.DestroyConstraint(tether);
        Assert.Equal(0, physics.ConstraintCount);
    }

    [Fact]
    public void JoltPhysics_TriangleMeshConvexHullSwingTwistAndSoftBody_SimulateCleanly()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 128)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();
        world.AddSystem(new Physics3DSyncSystem(physics));

        // 1. Static concave triangle-mesh floor (2x2 grid = 8 triangles)
        Vector3[] verts =
        [
            new(-10, 0, -10), new(0, -0.5f, -10), new(10, 0, -10),
            new(-10, 0,   0), new(0, -1.0f,   0), new(10, 0,   0),
            new(-10, 0,  10), new(0, -0.5f,  10), new(10, 0,  10)
        ];
        uint[] indices =
        [
            0,3,4, 0,4,1,  1,4,5, 1,5,2,
            3,6,7, 3,7,4,  4,7,8, 4,8,5
        ];
        physics.CreateTriangleMeshBody(verts, indices, Vector3.Zero, Quaternion.Identity);

        // 2. Dynamic convex-hull rock dropped onto the triangle mesh
        Vector3[] hullPts =
        [
            new(0, 0.6f, 0), new(0, -0.6f, 0),
            new(0.5f, 0.1f, 0.4f), new(-0.5f, 0.1f, 0.4f),
            new(0.4f, -0.1f, -0.5f), new(-0.4f, -0.1f, -0.5f)
        ];
        var rock = physics.CreateConvexHullBody(hullPts, BodyMotionType.Dynamic, new Vector3(0, 4, 0), Quaternion.Identity);
        var rockEntity = world.Spawn("HullRock");
        rockEntity.Set(new RigidBody3DData(rock, BodyMotionType.Dynamic));

        // 3. Two-limb SwingTwist joint
        var torso = physics.CreateBody(RigidBody3DDesc.DynamicBox(new Vector3(4, 5, 0), new Vector3(0.3f, 0.5f, 0.2f)));
        var arm = physics.CreateBody(RigidBody3DDesc.DynamicBox(new Vector3(4.8f, 5, 0), new Vector3(0.4f, 0.15f, 0.15f)));
        physics.CreateSwingTwistConstraint(new SwingTwistConstraint3DDesc(torso, arm, new Vector3(4.35f, 5, 0), Vector3.UnitX));

        // 4. Soft-body cloth sheet
        var cloth = physics.CreateSoftBodyCloth(new SoftBodyCloth3DDesc(new Vector3(-4, 4, 0), GridWidth: 8, GridHeight: 8, Spacing: 0.25f));
        Assert.True(cloth.IsValid);
        Assert.Equal(1, physics.ActiveSoftBodyCount);

        host.RunFrames(120, 1.0 / 60.0);

        // Convex hull rock should have landed in the valley of the triangle mesh near y in [-1.1, 0.2]
        Assert.InRange(rockEntity.Position.Y, -1.2f, 0.5f);
    }

    [Fact]
    public void Box2DPhysicsPlugin_Simulates2DGravityCollisionAndRaycastInWorld()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<Box2DPhysicsPlugin>()
            .AddWorld(maxEntities: 128)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var physics = host.Services.GetRequiredService<IPhysicsWorld2D>();
        world.AddSystem(new Physics2DSyncSystem(physics));

        // Static 2D floor at y = -1 (top surface at y = 0)
        var floorBody = physics.CreateBody(RigidBody2DDesc.StaticBox(new Vector2(0, -1), new Vector2(50, 1)));
        var floorEntity = world.Spawn("Floor2D");
        floorEntity.Set(new RigidBody2DData(floorBody, BodyMotionType.Static));

        // Dynamic 2D circle dropped from y = 5 with radius 0.5
        var circleBody = physics.CreateBody(RigidBody2DDesc.DynamicCircle(new Vector2(0, 5), radius: 0.5f));
        var circleEntity = world.Spawn("Circle2D");
        circleEntity.Position = new Vector3(0, 5, 0);
        circleEntity.Set(new RigidBody2DData(circleBody, BodyMotionType.Dynamic));

        // Simulate 2 seconds (120 frames at 60 Hz)
        host.RunFrames(120, 1.0 / 60.0);

        Assert.InRange(circleEntity.Position.Y, 0.35f, 1.2f);

        // Verify 2D raycast hits the static floor cleanly
        Assert.True(physics.TryRaycast(new Vector2(10, 5), -Vector2.UnitY, 20f, out var hit));
        Assert.InRange(hit.Point.Y, -0.1f, 0.1f);
    }

    [Fact]
    public void JoltPhysicsPlugin_BatchedBodyStates_AndDeactivateBody_RoundTripCleanly()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 64)
            .Build();

        host.Start();
        var physics = host.Services.GetRequiredService<IPhysicsWorld3D>();

        PhysicsBodyHandle bodyA = physics.CreateBody(RigidBody3DDesc.DynamicBox(new Vector3(0f, 5f, 0f), new Vector3(0.5f, 0.5f, 0.5f)));
        PhysicsBodyHandle bodyB = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(3f, 8f, -2f), 0.5f));

        Span<PhysicsBodyHandle> handles = stackalloc PhysicsBodyHandle[] { bodyA, bodyB };
        Span<BodyState> writeStates = stackalloc BodyState[]
        {
            new BodyState(
                new Vector3(10f, 4f, -6f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f),
                new Vector3(2f, -1f, 0.5f),
                new Vector3(0f, 0.75f, 0f),
                awake: true),
            new BodyState(
                new Vector3(-4f, 2f, 9f),
                Quaternion.Identity,
                Vector3.Zero,
                Vector3.Zero,
                awake: false)
        };

        physics.WriteBodyStates(handles, writeStates);

        Span<BodyState> readStates = stackalloc BodyState[2];
        physics.ReadBodyStates(handles, readStates);

        Assert.True(Vector3.Distance(writeStates[0].Position, readStates[0].Position) < 0.001f);
        Assert.True(Vector3.Distance(writeStates[0].LinearVelocity, readStates[0].LinearVelocity) < 0.001f);
        Assert.True(Vector3.Distance(writeStates[0].AngularVelocity, readStates[0].AngularVelocity) < 0.001f);
        Assert.True(readStates[0].Awake);

        Assert.True(Vector3.Distance(writeStates[1].Position, readStates[1].Position) < 0.001f);
        Assert.False(readStates[1].Awake);

        physics.DeactivateBody(bodyA);
        Assert.False(physics.IsAwake(bodyA));
    }
}
