namespace Aibou.Networking.Lockstep;

/// <summary>
/// Represents the complete set of all peers' deterministic input commands for a single lockstep simulation turn, backed by a preallocated session ring buffer with zero allocations.
/// </summary>
/// <typeparam name="TCommand">The unmanaged input command type.</typeparam>
public readonly struct LockstepCommandFrame<TCommand>
    where TCommand : unmanaged, INetInputCommand<TCommand>
{
    private readonly TCommand[]? _backing;
    private readonly int _offset;

    internal LockstepCommandFrame(uint turn, TCommand[] backing, int offset, int peerCount)
    {
        Turn = turn;
        _backing = backing;
        _offset = offset;
        PeerCount = peerCount;
    }

    /// <summary>Gets the 0-based lockstep turn index for this command frame.</summary>
    public uint Turn { get; }

    /// <summary>Gets the number of peers represented in this frame.</summary>
    public int PeerCount { get; }

    /// <summary>Gets a read-only span of all peers' commands ordered by peer index (<c>0..PeerCount-1</c>).</summary>
    public ReadOnlySpan<TCommand> Commands => _backing is null ? ReadOnlySpan<TCommand>.Empty : _backing.AsSpan(_offset, PeerCount);

    /// <summary>Gets the command submitted by <paramref name="peerIndex"/> for this turn.</summary>
    public TCommand GetCommand(int peerIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(peerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(peerIndex, PeerCount);
        return _backing![_offset + peerIndex];
    }
}
