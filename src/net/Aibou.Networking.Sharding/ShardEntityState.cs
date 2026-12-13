namespace Aibou.Networking.Sharding;

/// <summary>
/// Compact, ECS-free entity state snapshot replicated across S2S border bands and merged by <see cref="ShardGateway"/>.
/// </summary>
/// <param name="NetId">Stable network entity identifier preserved across shard transfers.</param>
/// <param name="AuthoritativeShard">The shard authoritative for this snapshot.</param>
/// <param name="Epoch">The monotonic authority epoch of this snapshot.</param>
/// <param name="X">World X position.</param>
/// <param name="Y">World Y position.</param>
/// <param name="Z">World Z position.</param>
/// <param name="Vx">World X velocity.</param>
/// <param name="Vy">World Y velocity.</param>
/// <param name="Vz">World Z velocity.</param>
/// <param name="Sequence">Monotonic per-entity update sequence.</param>
public readonly record struct ShardEntityState(
    NetEntityId NetId,
    ShardId AuthoritativeShard,
    uint Epoch,
    float X,
    float Y,
    float Z,
    float Vx,
    float Vy,
    float Vz,
    uint Sequence);
