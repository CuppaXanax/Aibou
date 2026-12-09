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
        var world = host.Services.GetRequiredService<Aibou.World.World>();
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
    }

    [Fact]
    public void Box2DPhysicsPlugin_Simulates2DGravityCollisionAndRaycastInWorld()
    {
        using var host = AibouHostBuilder.Create()
            .UsePlugin<Box2DPhysicsPlugin>()
            .AddWorld(maxEntities: 128)
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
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
}
