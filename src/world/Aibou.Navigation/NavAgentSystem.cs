using System.Numerics;
using Aibou.World;

namespace Aibou.Navigation;

/// <summary>
/// Steps the active <see cref="INavigationWorld"/> and synchronizes <see cref="NavAgentData"/> components
/// back into <see cref="EntityWorld"/> transforms with zero steady-state allocations.
/// </summary>
public sealed class NavAgentSystem(INavigationWorld navigation) : IWorldSystem
{
    private readonly INavigationWorld _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;

    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Write<NavAgentData>()
        .Write<Transform3DAccess>();

    /// <inheritdoc />
    public void Execute(EntityWorld world, float deltaTime)
    {
        _navigation.Step(deltaTime);

        var table = world.Table<NavAgentData>();
        var agents = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        for (int i = 0; i < agents.Length; i++)
        {
            ref NavAgentData data = ref agents[i];
            if (!data.Agent.IsValid || !_navigation.TryGetAgentState(data.Agent, out NavAgentState state))
            {
                continue;
            }

            data.Velocity = state.Velocity;
            data.TargetPosition = state.TargetPosition;
            data.Status = state.Status;
            data.HasTarget = state.HasTarget ? (byte)1 : (byte)0;

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = state.Position;

            if (data.SyncRotationToVelocity != 0)
            {
                float speedSq = state.Velocity.X * state.Velocity.X + state.Velocity.Z * state.Velocity.Z;
                if (speedSq > 1e-4f)
                {
                    float yaw = MathF.Atan2(state.Velocity.X, state.Velocity.Z);
                    transforms.GetRotationRef(slot) = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
                }
            }

            transforms.MarkDirty(slot);
        }
    }
}
