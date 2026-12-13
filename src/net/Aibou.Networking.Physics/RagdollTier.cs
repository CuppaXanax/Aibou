namespace Aibou.Networking.Physics;

/// <summary>
/// Selects the replication fidelity and bandwidth tier for a <see cref="NetRagdoll"/> relative to a receiving connection.
/// </summary>
public enum RagdollTier : byte
{
    /// <summary>High-fidelity near tier (&lt; 15 m, owner, or interacting): full root state plus dirty local limb rotations.</summary>
    Near = 0,

    /// <summary>Mid-range tier (15–40 m): root state plus mode, muscle strength, animation pose intent, and impulse events.</summary>
    Mid = 1,

    /// <summary>Far tier (&gt; 40 m): root position and rotation only for kinematic mesh display.</summary>
    Far = 2
}
