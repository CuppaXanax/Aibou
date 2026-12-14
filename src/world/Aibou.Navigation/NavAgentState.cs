using System.Numerics;

namespace Aibou.Navigation;

/// <summary>Snapshot of a crowd navigation agent's kinematic and pathfinding state.</summary>
/// <param name="Position">Current world-space position of the agent.</param>
/// <param name="Velocity">Current actual velocity after local obstacle avoidance.</param>
/// <param name="DesiredVelocity">Unconstrained velocity toward the next path corner.</param>
/// <param name="TargetPosition">Current requested destination in world space.</param>
/// <param name="Status">Current agent locomotion status.</param>
/// <param name="HasTarget">Whether the agent currently has an active movement target.</param>
/// <param name="IsOnOffMeshLink">Whether the agent is currently traversing an off-mesh link.</param>
public readonly record struct NavAgentState(
    Vector3 Position,
    Vector3 Velocity,
    Vector3 DesiredVelocity,
    Vector3 TargetPosition,
    NavAgentStatus Status,
    bool HasTarget,
    bool IsOnOffMeshLink);
