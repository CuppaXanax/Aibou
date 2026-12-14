using System.Numerics;

namespace Aibou.Navigation;

/// <summary>
/// Unmanaged ECS component binding an entity to a crowd agent inside an <see cref="INavigationWorld"/>.
/// </summary>
public struct NavAgentData
{
    /// <summary>Handle to the underlying crowd agent.</summary>
    public NavAgentHandle Agent;

    /// <summary>Last synchronized world-space velocity of the agent.</summary>
    public Vector3 Velocity;

    /// <summary>Last synchronized target position in world space.</summary>
    public Vector3 TargetPosition;

    /// <summary>Current locomotion status reported by the navigation world.</summary>
    public NavAgentStatus Status;

    /// <summary>Non-zero when the entity's transform rotation should automatically face its horizontal velocity.</summary>
    public byte SyncRotationToVelocity;

    /// <summary>Non-zero when the agent currently has an active target.</summary>
    public byte HasTarget;

    /// <summary>Initializes a new <see cref="NavAgentData"/> bound to the given crowd agent handle.</summary>
    /// <param name="agent">Crowd agent handle.</param>
    /// <param name="syncRotationToVelocity">Whether to orient the entity transform along its movement direction.</param>
    public NavAgentData(NavAgentHandle agent, bool syncRotationToVelocity = true)
    {
        Agent = agent;
        Velocity = Vector3.Zero;
        TargetPosition = Vector3.Zero;
        Status = NavAgentStatus.Idle;
        SyncRotationToVelocity = syncRotationToVelocity ? (byte)1 : (byte)0;
        HasTarget = 0;
    }
}
