using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.UnitTests;
using Aibou.World;
using Aibou.World.Components;
using Aibou.World.Systems;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Aibou.IntegrationTests;

public sealed class JoltPortalPhysicsTests
{
    [Fact]
    public void DisposingOneHostKeepsOtherPhysicsWorldUsable()
    {
        using var first = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().Build();
        using var second = AibouHostBuilder.Create().UsePlugin<JoltPhysicsPlugin>().Build();
        var retiring = first.Services.GetRequiredService<IPhysicsWorld3D>();
        var remaining = second.Services.GetRequiredService<IPhysicsWorld3D>();
        Assert.NotSame(retiring, remaining);
        first.Dispose();
        var body = remaining.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(Vector3.One), BodyMotionType.Static, Vector3.UnitY, Quaternion.Identity));
        Assert.Equal(Vector3.UnitY, remaining.GetPosition(body));
    }

    [Fact]
    public void Raycast_AllSixBoxFaces_ReturnsAccurateSurfaceNormalsAndUserData()
    {
        using var physics = new JoltPhysicsWorld3D(Vector3.Zero);
        const ulong expectedUserData = 0x1234ABCDUL;
        var box = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1f, 1f)),
            BodyMotionType.Static,
            Vector3.Zero,
            Quaternion.Identity,
            UserData: expectedUserData));

        (Vector3 Origin, Vector3 Dir, Vector3 ExpectedNormal)[] probes =
        [
            (new Vector3(3f, 0f, 0f), -Vector3.UnitX, Vector3.UnitX),
            (new Vector3(-3f, 0f, 0f), Vector3.UnitX, -Vector3.UnitX),
            (new Vector3(0f, 3f, 0f), -Vector3.UnitY, Vector3.UnitY),
            (new Vector3(0f, -3f, 0f), Vector3.UnitY, -Vector3.UnitY),
            (new Vector3(0f, 0f, 3f), -Vector3.UnitZ, Vector3.UnitZ),
            (new Vector3(0f, 0f, -3f), Vector3.UnitZ, -Vector3.UnitZ)
        ];

        foreach (var (origin, dir, expectedNormal) in probes)
        {
            Assert.True(physics.TryRaycast(origin, dir, 10f, out var hit));
            Assert.Equal(box, hit.Body);
            Assert.Equal(expectedUserData, hit.UserData);
            Assert.True(
                Vector3.Distance(hit.Normal, expectedNormal) < 1e-3f,
                $"Expected normal {expectedNormal}, got {hit.Normal}");
        }
    }

    [Fact]
    public void RaycastFilter_IgnoresBodies_MasksLayers_AndTogglesSensors()
    {
        using var physics = new JoltPhysicsWorld3D(Vector3.Zero);

        var sensor = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1f, 0.25f)),
            BodyMotionType.Static,
            new Vector3(0f, 0f, 2f),
            Quaternion.Identity,
            IsSensor: true,
            Layer: 0));

        var frontWall = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1f, 0.25f)),
            BodyMotionType.Static,
            new Vector3(0f, 0f, 4f),
            Quaternion.Identity,
            Layer: 1));

        var backWall = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1f, 0.25f)),
            BodyMotionType.Static,
            new Vector3(0f, 0f, 6f),
            Quaternion.Identity,
            Layer: 2));

        // Default filter skips sensors -> hits frontWall.
        Assert.True(physics.TryRaycast(Vector3.Zero, Vector3.UnitZ, 20f, out var hit1));
        Assert.Equal(frontWall, hit1.Body);

        // IncludeSensors = true -> hits sensor.
        var sensorFilter = new RaycastFilter3D(includeSensors: true);
        Assert.True(physics.TryRaycast(Vector3.Zero, Vector3.UnitZ, 20f, in sensorFilter, out var hit2));
        Assert.Equal(sensor, hit2.Body);

        // Ignore frontWall -> hits backWall.
        var ignoreFront = new RaycastFilter3D(ignore0: frontWall);
        Assert.True(physics.TryRaycast(Vector3.Zero, Vector3.UnitZ, 20f, in ignoreFront, out var hit3));
        Assert.Equal(backWall, hit3.Body);

        // LayerMask only layer 2 -> hits backWall.
        var layer2Only = new RaycastFilter3D(layerMask: 1u << 2);
        Assert.True(physics.TryRaycast(Vector3.Zero, Vector3.UnitZ, 20f, in layer2Only, out var hit4));
        Assert.Equal(backWall, hit4.Body);
    }

    [Fact]
    public void LayerCollisionMatrix_DisablesCollision_AndThrowsAfterFirstBody()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));
        physics.SetLayerCollision(1, 2, false);

        // Static floor on layer 2, dynamic sphere on layer 1 -> should pass right through floor.
        physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(10f, 0.5f, 10f)),
            BodyMotionType.Static,
            new Vector3(0f, -0.5f, 0f),
            Quaternion.Identity,
            Layer: 2));

        Assert.Throws<InvalidOperationException>(() => physics.SetLayerCollision(1, 2, true));

        var sphere = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Sphere(0.5f),
            BodyMotionType.Dynamic,
            new Vector3(0f, 1.0f, 0f),
            Quaternion.Identity,
            Layer: 1));

        for (int i = 0; i < 60; i++)
        {
            physics.Step(1f / 60f);
        }

        Assert.True(physics.GetPosition(sphere).Y < -1.0f, $"Sphere should pass through layer-2 floor; Y={physics.GetPosition(sphere).Y}");
    }

    [Fact]
    public void IgnoreCollision_AllowsPassThrough_ThenRestoresCollision()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));

        var floor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 0.5f, 10f)));
        var sphere = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(0f, 1.0f, 0f), 0.5f));

        physics.IgnoreCollision(floor, sphere, true);
        for (int i = 0; i < 60; i++)
        {
            physics.Step(1f / 60f);
        }

        Assert.True(physics.GetPosition(sphere).Y < -1.0f, "Sphere should pass through floor while ignored.");

        // Re-enable collision, reset sphere above floor, verify it lands on floor.
        physics.IgnoreCollision(floor, sphere, false);
        physics.SetPositionAndRotation(sphere, new Vector3(0f, 1.0f, 0f), Quaternion.Identity);
        physics.SetLinearVelocity(sphere, Vector3.Zero);
        for (int i = 0; i < 60; i++)
        {
            physics.Step(1f / 60f);
        }

        Assert.True(physics.GetPosition(sphere).Y > 0.35f, $"Sphere should rest on floor; Y={physics.GetPosition(sphere).Y}");
    }

    [Fact]
    public void Sensor_FiresAddedAndRemovedOnce_AndSyntheticRemovedOnDestroy()
    {
        using var physics = new JoltPhysicsWorld3D(Vector3.Zero);

        var sensor = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1f, 1f)),
            BodyMotionType.Static,
            Vector3.Zero,
            Quaternion.Identity,
            IsSensor: true));

        var body = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Sphere(0.5f),
            BodyMotionType.Dynamic,
            new Vector3(-3f, 0f, 0f),
            Quaternion.Identity,
            GravityFactor: 0f));
        physics.SetLinearVelocity(body, new Vector3(6f, 0f, 0f));

        int added = 0, removed = 0;
        for (int i = 0; i < 90; i++)
        {
            physics.Step(1f / 60f);
            while (physics.TryDequeueContactEvent(out var evt))
            {
                if (!evt.IsSensor)
                {
                    continue;
                }

                if (evt.Type == ContactEventType.Added)
                {
                    added++;
                }

                if (evt.Type == ContactEventType.Removed)
                {
                    removed++;
                }
            }
        }

        Assert.Equal(1, added);
        Assert.Equal(1, removed);

        // Destroy while overlapping sensor -> must emit synthetic Removed with IsSensor == true.
        var body2 = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Sphere(0.5f),
            BodyMotionType.Dynamic,
            Vector3.Zero,
            Quaternion.Identity,
            GravityFactor: 0f));
        physics.Step(1f / 60f);

        int enter2 = 0, exit2 = 0;
        while (physics.TryDequeueContactEvent(out var evt))
        {
            if (evt.IsSensor && evt.Type == ContactEventType.Added)
            {
                enter2++;
            }
        }
        Assert.Equal(1, enter2);

        physics.DestroyBody(body2);
        while (physics.TryDequeueContactEvent(out var evt))
        {
            if (evt.IsSensor && evt.Type == ContactEventType.Removed)
            {
                exit2++;
            }
        }
        Assert.Equal(1, exit2);
        _ = sensor;
    }

    [Fact]
    public void CcdSphere_HighSpeedVsThinWall_DoesNotTunnel()
    {
        using var physics = new JoltPhysicsWorld3D(Vector3.Zero);

        // 0.05m thick wall centered at Z = 5.0 (half-extent Z = 0.025m).
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, 0f, 5f), new Vector3(5f, 5f, 0.025f)));

        var bullet = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Sphere(0.1f),
            BodyMotionType.Dynamic,
            new Vector3(0f, 0f, 0f),
            Quaternion.Identity,
            Restitution: 0.2f,
            UseCcd: true,
            GravityFactor: 0f));
        physics.SetLinearVelocity(bullet, new Vector3(0f, 0f, 200f));

        for (int i = 0; i < 10; i++)
        {
            physics.Step(1f / 60f);
        }

        float z = physics.GetPosition(bullet).Z;
        Assert.True(z < 5.0f, $"CCD sphere tunneled through 0.05m wall! Z={z}");
    }

    [Fact]
    public void CharacterVirtual_Steps_Slopes_Push_KinematicPlatform_And_Sensor()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));

        // 1. Floor + 0.3m climbable step + 0.6m blocking ledge.
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 0.5f, 20f)));
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, 0.15f, -3f), new Vector3(2f, 0.15f, 1f)));
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, 0.30f, 3f), new Vector3(2f, 0.30f, 1f)));

        var ch = physics.CreateCharacter(new Character3DDesc(
            Radius: 0.35f,
            HalfHeight: 0.55f,
            Position: new Vector3(0f, 0.9f, 0f),
            MaxSlopeAngleRadians: 45f * MathF.PI / 180f,
            StepHeight: 0.35f,
            Mass: 70f,
            MaxStrength: 200f));

        // Settle on floor.
        for (int i = 0; i < 15; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
        }
        Assert.Equal(CharacterGroundState.OnGround, physics.GetGroundState(ch));

        // Walk -Z over 0.3m step -> should climb onto Y ~ 1.2m.
        for (int i = 0; i < 60; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, new Vector3(0f, 0f, -4f));
            physics.Step(1f / 60f);
        }
        Assert.True(physics.GetCharacterPosition(ch).Y > 1.1f, $"Character should climb 0.3m step; pos={physics.GetCharacterPosition(ch)}");

        // Reset and walk +Z into 0.6m ledge -> should be blocked before Z = 2.0.
        physics.SetCharacterPosition(ch, new Vector3(0f, 0.9f, 0f));
        physics.SetCharacterVelocity(ch, Vector3.Zero);
        for (int i = 0; i < 60; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, new Vector3(0f, 0f, 4f));
            physics.Step(1f / 60f);
        }
        Assert.True(physics.GetCharacterPosition(ch).Z < 2.0f, $"Character should be blocked by 0.6m ledge; pos={physics.GetCharacterPosition(ch)}");

        // 2. 60-degree slope (slides, OnSteepGround) vs 30-degree slope (stands still, OnGround).
        var steepRamp = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(3f, 0.1f, 3f)),
            BodyMotionType.Static,
            new Vector3(10f, 3f, 0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 60f * MathF.PI / 180f)));
        physics.SetCharacterPosition(ch, new Vector3(10f, 4.5f, 0f));
        physics.SetCharacterVelocity(ch, Vector3.Zero);
        bool sawSteep = false;
        for (int i = 0; i < 45; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
            if (physics.GetGroundState(ch) == CharacterGroundState.OnSteepGround)
            {
                sawSteep = true;
            }
        }
        Assert.True(sawSteep, "Character should detect OnSteepGround on 60-degree slope.");

        // 30-degree slope.
        physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(3f, 0.1f, 3f)),
            BodyMotionType.Static,
            new Vector3(-10f, 3f, 0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 30f * MathF.PI / 180f)));
        physics.SetCharacterPosition(ch, new Vector3(-10f, 4.3f, 0f));
        physics.SetCharacterVelocity(ch, Vector3.Zero);
        for (int i = 0; i < 45; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
        }
        Assert.Equal(CharacterGroundState.OnGround, physics.GetGroundState(ch));

        // 3. Push a 10 kg dynamic cube across the floor.
        var cube = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(0.4f, 0.4f, 0.4f)),
            BodyMotionType.Dynamic,
            new Vector3(0f, 0.45f, -7f),
            Quaternion.Identity,
            Friction: 0.2f,
            Mass: 10f));
        physics.SetCharacterPosition(ch, new Vector3(0f, 0.9f, -5.8f));
        physics.SetCharacterVelocity(ch, Vector3.Zero);
        float startCubeZ = physics.GetPosition(cube).Z;
        for (int i = 0; i < 60; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, new Vector3(0f, 0f, -4f));
            physics.Step(1f / 60f);
        }
        Assert.True(physics.GetPosition(cube).Z < startCubeZ - 0.5f, $"Character should push cube; startZ={startCubeZ}, endZ={physics.GetPosition(cube).Z}");

        // 4. Ride a moving kinematic platform without slipping.
        var platform = physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(2f, 0.2f, 2f)),
            BodyMotionType.Kinematic,
            new Vector3(0f, 5f, -15f),
            Quaternion.Identity));
        physics.SetCharacterPosition(ch, new Vector3(0f, 6.1f, -15f));
        physics.SetCharacterVelocity(ch, Vector3.Zero);
        for (int i = 0; i < 15; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
        }
        float startCharX = physics.GetCharacterPosition(ch).X;
        for (int i = 1; i <= 30; i++)
        {
            float targetX = i * (3f / 60f);
            physics.MoveKinematic(platform, new Vector3(targetX, 5f, -15f), Quaternion.Identity, 1f / 60f);
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
        }
        float endCharX = physics.GetCharacterPosition(ch).X;
        Assert.True(endCharX > startCharX + 1.0f, $"Character should ride kinematic platform; startX={startCharX}, endX={endCharX}");

        // 5. Trigger a sensor volume via inner body.
        physics.DrainContactEvents();
        physics.CreateBody(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1.5f, 1.5f, 1.5f)),
            BodyMotionType.Static,
            new Vector3(0f, 1f, 10f),
            Quaternion.Identity,
            IsSensor: true));
        physics.SetCharacterPosition(ch, new Vector3(0f, 1f, 10f));
        bool triggered = false;
        for (int i = 0; i < 10; i++)
        {
            physics.UpdateCharacter(ch, 1f / 60f, Vector3.Zero);
            physics.Step(1f / 60f);
            while (physics.TryDequeueContactEvent(out var evt))
            {
                if (evt.IsSensor && evt.Type == ContactEventType.Added)
                {
                    triggered = true;
                }
            }
        }
        Assert.True(triggered, "Character inner body should trigger sensor volume.");

        physics.DestroyCharacter(ch);
        _ = steepRamp;
    }

    [Fact]
    public void EntityOwnedLifetimes_100Resets_ZeroLeaks_WithoutDI_And_ConstraintCleanup()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));
        var renderScene = new RenderScene();
        using var world = new EntityWorld();
        var builder = new AibouHostBuilder();
        // Intentionally do NOT register IPhysicsWorld3D in DI; UsePhysics3D must bind it directly.
        builder.AddSubsystem(_ => world);
        using var host = builder.Build();
        host.Start();

        world.AddSystem(new RenderSyncSystem(renderScene));
        world.UsePhysics3D(physics);

        for (int reload = 0; reload < 100; reload++)
        {
            var floor = world.Spawn("Floor", new Transform(new Vector3(0f, -0.5f, 0f), Quaternion.Identity, Vector3.One));
            var floorBody = floor.AddRigidBody3D(RigidBody3DDesc.StaticBox(Vector3.Zero, new Vector3(10f, 0.5f, 10f))).Body;

            var box = world.Spawn("Box", new Transform(new Vector3(0f, 2f, 0f), Quaternion.Identity, Vector3.One));
            var boxBody = box.AddRigidBody3D(RigidBody3DDesc.DynamicBox(Vector3.Zero, new Vector3(0.5f, 0.5f, 0.5f))).Body;
            box.Set(RenderModelData.Create(default));
            box.Set(new AnimatorData(default));

            // Create a constraint between floor and box; destroying bodies via world.Reset must also clean up the constraint.
            physics.CreateDistanceConstraint(new DistanceConstraint3DDesc(floorBody, boxBody, Vector3.Zero, new Vector3(0f, 2f, 0f), 1f, 3f));
            Assert.Equal(1, physics.ConstraintCount);

            // Verify TryGetEntity works without DI registration.
            Assert.True(world.TryGetEntity(boxBody, out var resolved));
            Assert.Equal(box.Id, resolved);

            host.Tick(1f / 60f);
            Assert.True(renderScene.ActiveInstanceCount > 0, "RenderScene should contain active instances before world.Reset().");

            world.Reset();

            Assert.Equal(0, physics.BodyCount);
            Assert.Equal(0, physics.ConstraintCount);
            Assert.Equal(0, world.EntityCount);
            Assert.Equal(0, renderScene.ActiveInstanceCount);
        }

        // Verify default(RaycastFilter3D) treats LayerMask == 0 as all layers.
        physics.CreateBody(RigidBody3DDesc.StaticBox(Vector3.Zero, Vector3.One) with { Layer = 3 });
        RaycastFilter3D defaultFilter = default;
        Assert.True(physics.TryRaycast(new Vector3(0f, 5f, 0f), -Vector3.UnitY, 20f, in defaultFilter, out _));
    }
}

[Collection("AllocationGate")]
public sealed class JoltAllocationGateTests
{
    [Fact]
    public void PhysicsStepAndRaycast_ZeroTotalAllocations_ProcessWide()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));
        physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 0.5f, 10f)));
        var sphere = physics.CreateBody(RigidBody3DDesc.DynamicSphere(new Vector3(0f, 2f, 0f), 0.5f));
        var filter = new RaycastFilter3D(ignore0: sphere);

        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            physics.Step(1f / 60f);
            physics.TryRaycast(new Vector3(0f, 5f, 0f), -Vector3.UnitY, 20f, in filter, out _);
        });
    }

    [Fact]
    public void Character3DSystem_And_TriggerSystem_WalkingInAndOutOfSensor_ZeroTotalAllocations()
    {
        using var physics = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));
        using var world = new EntityWorld();
        var builder = new AibouHostBuilder();
        builder.AddSubsystem(_ => world);
        using var host = builder.Build();
        host.Start();

        world.UsePhysics3D(physics);

        // Floor
        var floor = world.Spawn("Floor", new Transform(new Vector3(0f, -0.5f, 0f), Quaternion.Identity, Vector3.One));
        floor.AddRigidBody3D(RigidBody3DDesc.StaticBox(Vector3.Zero, new Vector3(30f, 0.5f, 30f)));

        // Sensor volume at X = [2, 4]
        var sensor = world.Spawn("Sensor", new Transform(new Vector3(3f, 1f, 0f), Quaternion.Identity, Vector3.One));
        sensor.AddRigidBody3D(new RigidBody3DDesc(
            ColliderShape3D.Box(new Vector3(1f, 1.5f, 2f)),
            BodyMotionType.Static,
            Vector3.Zero,
            Quaternion.Identity,
            IsSensor: true));

        // Character walking back and forth across X = [0, 6] through the sensor volume
        var player = world.Spawn("Player", new Transform(new Vector3(0f, 0.9f, 0f), Quaternion.Identity, Vector3.One));
        var charHandle = physics.CreateCharacter(new Character3DDesc(Radius: 0.35f, HalfHeight: 0.55f, Position: new Vector3(0f, 0.9f, 0f), UserData: player.Id.RawValue));
        player.Set(new CharacterController3DData(charHandle, new Vector3(0f, 0.9f, 0f)));

        world.Signals.Connect(sensor.Id, Physics3DTriggerSystem.TriggerEnter, player.Id, Physics3DTriggerSystem.TriggerEnter);
        world.Signals.Connect(sensor.Id, Physics3DTriggerSystem.TriggerExit, player.Id, Physics3DTriggerSystem.TriggerExit);

        int triggerEnters = 0;
        int triggerExits = 0;
        int frame = 0;
        var charTable = world.Table<CharacterController3DData>();

        void TickOneFrame()
        {
            // Oscillate velocity every 60 frames so the character repeatedly walks into and out of the sensor.
            float dir = ((frame / 60) % 2 == 0) ? 6f : -6f;
            frame++;
            ref var ctrl = ref charTable.GetRef(player.Id);
            ctrl.DesiredVelocity = new Vector3(dir, 0f, 0f);

            host.Tick(1f / 60f);

            var signals = world.Signals.Delivered;
            for (int i = 0; i < signals.Length; i++)
            {
                if (signals[i].Id == Physics3DTriggerSystem.TriggerEnter)
                {
                    triggerEnters++;
                }
                else if (signals[i].Id == Physics3DTriggerSystem.TriggerExit)
                {
                    triggerExits++;
                }
            }
        }

        // Warmup for 180 frames (3 full oscillations so sensor enter & exit paths are exercised and warmed up),
        // then measure 300 frames process-wide with GC.GetTotalAllocatedBytes(precise: true).
        AllocationGate.AssertZeroTotalAllocations(TickOneFrame, warmupFrames: 180, measuredFrames: 300);

        Assert.True(triggerEnters >= 2, $"Expected repeated sensor enter signals during oscillation, got {triggerEnters}.");
        Assert.True(triggerExits >= 2, $"Expected repeated sensor exit signals during oscillation, got {triggerExits}.");
    }
}
