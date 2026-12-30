using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Advances <see cref="IPhysicsWorld3D"/> during <see cref="TickPhase.FixedPhysics"/> and synchronizes dynamic body transforms back into <see cref="TransformStorage"/>.
/// </summary>
public sealed class Physics3DSyncSystem(IPhysicsWorld3D physics) : IWorldSystem
{
    private PhysicsBodyHandle[] _dynamicBodyHandles = Array.Empty<PhysicsBodyHandle>();
    private PhysicsBodyTransform3D[] _dynamicBodyTransforms = Array.Empty<PhysicsBodyTransform3D>();

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Write<IPhysicsWorld3D>()
        .Write<RigidBody3DData>()
        .Write<Transform3DAccess>();
    /// <summary>Gets or sets the last synced body count.</summary>
    public int LastSyncedBodyCount { get; private set; }

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        var table = world.Table<RigidBody3DData>();
        var bodies = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        // Drive kinematic bodies from ECS transforms into physics before stepping.
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType != BodyMotionType.Kinematic || !bodies[i].Body.IsValid)
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            physics.MoveKinematic(
                bodies[i].Body,
                transforms.GetPositionRef(slot),
                transforms.GetRotationRef(slot),
                deltaTime);
        }

        physics.Step(deltaTime);

        int dynamicCount = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType == BodyMotionType.Dynamic && bodies[i].Body.IsValid)
            {
                dynamicCount++;
            }
        }

        if (_dynamicBodyHandles.Length < dynamicCount)
        {
            Array.Resize(ref _dynamicBodyHandles, dynamicCount);
            Array.Resize(ref _dynamicBodyTransforms, dynamicCount);
        }

        int dynamicIndex = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType == BodyMotionType.Dynamic && bodies[i].Body.IsValid)
            {
                _dynamicBodyHandles[dynamicIndex++] = bodies[i].Body;
            }
        }

        physics.ReadDynamicBodyTransforms(
            _dynamicBodyHandles.AsSpan(0, dynamicCount),
            _dynamicBodyTransforms.AsSpan(0, dynamicCount));

        int synced = 0;
        dynamicIndex = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType != BodyMotionType.Dynamic || !bodies[i].Body.IsValid)
            {
                continue;
            }

            PhysicsBodyTransform3D bodyTransform = _dynamicBodyTransforms[dynamicIndex++];
            if (!bodyTransform.IsAwake)
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = bodyTransform.Position;
            transforms.GetRotationRef(slot) = bodyTransform.Rotation;
            transforms.MarkDirty(slot);
            synced++;
        }
        LastSyncedBodyCount = synced;
    }
}
