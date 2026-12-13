namespace Aibou.Networking.Lockstep;

/// <summary>
/// Describes a deterministic lockstep state-checksum mismatch detected between the local simulation and a remote peer on a specific turn.
/// </summary>
/// <param name="Turn">The lockstep turn index where the checksum diverged.</param>
/// <param name="RemotePeerIndex">The peer index that reported the conflicting checksum.</param>
/// <param name="LocalChecksum">The local deterministic 32-bit state checksum recorded for <paramref name="Turn"/>.</param>
/// <param name="RemoteChecksum">The remote peer's 32-bit state checksum for <paramref name="Turn"/>.</param>
public readonly record struct LockstepDesyncEvent(
    uint Turn,
    int RemotePeerIndex,
    uint LocalChecksum,
    uint RemoteChecksum);
