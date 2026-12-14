namespace Aibou.Navigation;

/// <summary>Current movement state of a navigation crowd agent.</summary>
public enum NavAgentStatus
{
    /// <summary>The agent handle is invalid or removed.</summary>
    Invalid = 0,

    /// <summary>The agent is stationary with no active target.</summary>
    Idle = 1,

    /// <summary>The agent is actively moving along a navigation corridor.</summary>
    Moving = 2,

    /// <summary>The agent is currently traversing an off-mesh link (such as a jump or ladder).</summary>
    OffMeshLink = 3,

    /// <summary>The agent cannot make progress toward its target.</summary>
    Blocked = 4,
}
