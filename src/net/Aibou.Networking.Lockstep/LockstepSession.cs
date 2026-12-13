using System.Runtime.InteropServices;
using Aibou.Core.Memory;

namespace Aibou.Networking.Lockstep;

/// <summary>
/// Coordinates deterministic RTS lockstep command frames over any <see cref="INetTransport"/> with configurable input delay turns, redundant command retransmission for packet-loss resilience, and per-turn deterministic state checksum desync detection with zero steady-state allocations.
/// </summary>
/// <typeparam name="TCommand">The unmanaged input command type exchanged between peers.</typeparam>
public sealed class LockstepSession<TCommand>
    where TCommand : unmanaged, INetInputCommand<TCommand>
{
    private const byte PacketTagLockstep = 0x4C; // 'L'
    private const int DefaultRingCapacity = 128;

    private readonly INetTransport _transport;
    private readonly int _ringCapacity;
    private readonly int _ringMask;
    private readonly int _redundantHistoryCount;
    private readonly NetConnectionId[] _peerConnections;
    private readonly uint[] _peerAckedTurns;
    private readonly TCommand[] _commandRing; // [slot * PeerCount + peerIndex]
    private readonly uint[] _slotTurns;
    private readonly uint[] _receivedPeerMasks;
    private readonly uint _allPeersMask;

    private readonly TCommand[] _localHistory;
    private readonly uint[] _localHistoryTurns;
    private readonly bool[] _localHistoryValid;

    private readonly uint[] _localChecksums;
    private readonly uint[] _localChecksumTurns;
    private readonly bool[] _localChecksumValid;

    private readonly uint[] _remoteChecksums;      // [slot * PeerCount + peerIndex]
    private readonly uint[] _remoteChecksumTurns;  // [slot * PeerCount + peerIndex]
    private readonly bool[] _remoteChecksumValid;  // [slot * PeerCount + peerIndex]

    private readonly SpscRing<LockstepDesyncEvent> _desyncEvents;
    private readonly byte[] _sendScratch;

    private uint _currentTurn;
    private uint _nextLocalInputTurn;
    private uint _lastRecordedChecksumTurn;
    private uint _lastRecordedChecksum;
    private bool _hasRecordedChecksum;
    private bool _desyncDetected;

    /// <summary>
    /// Initializes a new instance of the <see cref="LockstepSession{TCommand}"/> class.
    /// </summary>
    /// <param name="transport">The underlying <see cref="INetTransport"/> used to send and receive command packets.</param>
    /// <param name="localPeerIndex">The 0-based index of the local peer (0..<paramref name="peerCount"/> - 1).</param>
    /// <param name="peerCount">The total number of participating peers (1..32).</param>
    /// <param name="inputDelayTurns">The number of lockstep turns of input delay (defaults to 2).</param>
    /// <param name="redundantHistoryCount">The number of recent local turn commands packed redundantly into every packet for packet-loss recovery (defaults to 8).</param>
    /// <param name="ringCapacity">Power-of-two capacity of the turn ring buffer (defaults to 128).</param>
    public LockstepSession(
        INetTransport transport,
        int localPeerIndex,
        int peerCount,
        int inputDelayTurns = 2,
        int redundantHistoryCount = 8,
        int ringCapacity = DefaultRingCapacity)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentOutOfRangeException.ThrowIfLessThan(peerCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(peerCount, 32);
        ArgumentOutOfRangeException.ThrowIfNegative(localPeerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(localPeerIndex, peerCount);
        ArgumentOutOfRangeException.ThrowIfNegative(inputDelayTurns);
        ArgumentOutOfRangeException.ThrowIfLessThan(redundantHistoryCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(redundantHistoryCount, 32);
        if (ringCapacity < 16 || (ringCapacity & (ringCapacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ringCapacity), "ringCapacity must be a power of two >= 16.");
        }

        _transport = transport;
        LocalPeerIndex = localPeerIndex;
        PeerCount = peerCount;
        InputDelayTurns = inputDelayTurns;
        _redundantHistoryCount = redundantHistoryCount;
        _ringCapacity = ringCapacity;
        _ringMask = ringCapacity - 1;
        _allPeersMask = peerCount == 32 ? uint.MaxValue : ((1u << peerCount) - 1u);

        _peerConnections = new NetConnectionId[peerCount];
        _peerAckedTurns = new uint[peerCount];
        _commandRing = new TCommand[ringCapacity * peerCount];
        _slotTurns = new uint[ringCapacity];
        _receivedPeerMasks = new uint[ringCapacity];

        _localHistory = new TCommand[ringCapacity];
        _localHistoryTurns = new uint[ringCapacity];
        _localHistoryValid = new bool[ringCapacity];

        _localChecksums = new uint[ringCapacity];
        _localChecksumTurns = new uint[ringCapacity];
        _localChecksumValid = new bool[ringCapacity];

        _remoteChecksums = new uint[ringCapacity * peerCount];
        _remoteChecksumTurns = new uint[ringCapacity * peerCount];
        _remoteChecksumValid = new bool[ringCapacity * peerCount];

        _desyncEvents = new SpscRing<LockstepDesyncEvent>(64);
        _sendScratch = new byte[PacketBufferPool.SafePayloadBudget];

        // Pre-seed default commands for initial delay turns [0 .. inputDelayTurns - 1] across all peers
        // so turn 0 can begin immediately with deterministic initial input delay.
        for (uint turn = 0; turn < (uint)inputDelayTurns; turn++)
        {
            int slot = (int)(turn & (uint)_ringMask);
            _slotTurns[slot] = turn;
            _receivedPeerMasks[slot] = _allPeersMask;
            int baseIdx = slot * peerCount;
            for (int p = 0; p < peerCount; p++)
            {
                _commandRing[baseIdx + p] = default;
            }
        }

        _currentTurn = 0u;
        _nextLocalInputTurn = (uint)inputDelayTurns;
    }

    /// <summary>Gets the 0-based index of the local peer.</summary>
    public int LocalPeerIndex { get; }

    /// <summary>Gets the total number of participating peers.</summary>
    public int PeerCount { get; }

    /// <summary>Gets the configured input delay in lockstep turns.</summary>
    public int InputDelayTurns { get; }

    /// <summary>Gets the next lockstep turn waiting to execute.</summary>
    public uint CurrentTurn => _currentTurn;

    /// <summary>Gets the next turn index that will be assigned by <see cref="SubmitLocalCommand(in TCommand, out uint)"/>.</summary>
    public uint NextLocalInputTurn => _nextLocalInputTurn;

    /// <summary>Gets a value indicating whether any checksum mismatch has been detected against a remote peer.</summary>
    public bool DesyncDetected => _desyncDetected;

    /// <summary>
    /// Maps a remote peer index to its <see cref="NetConnectionId"/> on the underlying <see cref="INetTransport"/>.
    /// </summary>
    public void SetPeerConnection(int peerIndex, NetConnectionId connectionId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(peerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(peerIndex, PeerCount);
        _peerConnections[peerIndex] = connectionId;
    }

    /// <summary>
    /// Attempts to submit the local player's command for <see cref="NextLocalInputTurn"/> and broadcast it (along with unacknowledged/redundant command history and the latest state checksum) to all registered remote peers.
    /// Returns <see langword="false"/> without overwriting the ring buffer if the local input lead has reached the ring buffer capacity (<c>NextLocalInputTurn - CurrentTurn &gt;= ringCapacity - 1</c>).
    /// </summary>
    /// <param name="command">The local player's input command.</param>
    /// <param name="assignedTurn">When this method returns <see langword="true"/>, contains the turn index assigned to <paramref name="command"/>.</param>
    /// <returns><see langword="true"/> if the command was accepted; <see langword="false"/> if the turn ring is full and waiting for remote peers to catch up.</returns>
    public bool SubmitLocalCommand(in TCommand command, out uint assignedTurn)
    {
        uint oldestTrackedTurn = _currentTurn;
        for (int peer = 0; peer < PeerCount; peer++)
        {
            if (peer != LocalPeerIndex && _peerConnections[peer].IsValid && _peerAckedTurns[peer] < oldestTrackedTurn)
            {
                oldestTrackedTurn = _peerAckedTurns[peer];
            }
        }

        if (_nextLocalInputTurn - oldestTrackedTurn >= (uint)(_ringCapacity - 1))
        {
            assignedTurn = 0u;
            BroadcastRecentCommands();
            return false;
        }

        uint targetTurn = _nextLocalInputTurn++;
        assignedTurn = targetTurn;
        StorePeerCommand(targetTurn, LocalPeerIndex, in command);

        int histSlot = (int)(targetTurn & (uint)_ringMask);
        _localHistory[histSlot] = command;
        _localHistoryTurns[histSlot] = targetTurn;
        _localHistoryValid[histSlot] = true;

        BroadcastRecentCommands();
        return true;
    }

    /// <summary>
    /// Attempts to submit the local player's command for <see cref="NextLocalInputTurn"/> and broadcast it to all registered remote peers.
    /// Returns <see langword="false"/> without overwriting the ring buffer if the turn ring is full.
    /// </summary>
    public bool SubmitLocalCommand(in TCommand command) => SubmitLocalCommand(in command, out _);

    /// <summary>
    /// Drains all pending packets from the underlying <see cref="INetTransport"/>, applies authenticated remote peer commands, and verifies remote turn checksums.
    /// </summary>
    public void PollNetwork()
    {
        while (_transport.TryPollEvent(out NetTransportEvent ev))
        {
            if (ev.Kind == NetTransportEventKind.Data)
            {
                try
                {
                    ProcessIncomingPacket(ev.ConnectionId, ev.Packet.Payload);
                }
                finally
                {
                    ev.Packet.Release();
                }
            }
        }
    }

    /// <summary>
    /// Attempts to advance the lockstep simulation by one turn.
    /// Succeeds ONLY when every peer's command for <see cref="CurrentTurn"/> has been received; otherwise re-broadcasts recent local commands to recover from packet loss and returns <see langword="false"/>.
    /// </summary>
    public bool TryAdvanceTurn(out LockstepCommandFrame<TCommand> frame)
    {
        int slot = (int)(_currentTurn & (uint)_ringMask);
        if (_slotTurns[slot] != _currentTurn || (_receivedPeerMasks[slot] & _allPeersMask) != _allPeersMask)
        {
            BroadcastRecentCommands();
            frame = default;
            return false;
        }

        frame = new LockstepCommandFrame<TCommand>(_currentTurn, _commandRing, slot * PeerCount, PeerCount);
        _currentTurn++;
        return true;
    }

    /// <summary>
    /// Records the local simulation's deterministic 32-bit state checksum for <paramref name="turn"/> and immediately checks it against any already-received remote checksums for that turn.
    /// </summary>
    public void RecordTurnChecksum(uint turn, uint stateChecksum)
    {
        int slot = (int)(turn & (uint)_ringMask);
        _localChecksums[slot] = stateChecksum;
        _localChecksumTurns[slot] = turn;
        _localChecksumValid[slot] = true;

        _lastRecordedChecksumTurn = turn;
        _lastRecordedChecksum = stateChecksum;
        _hasRecordedChecksum = true;

        int baseIdx = slot * PeerCount;
        for (int peer = 0; peer < PeerCount; peer++)
        {
            if (peer == LocalPeerIndex)
            {
                continue;
            }

            int idx = baseIdx + peer;
            if (_remoteChecksumValid[idx] && _remoteChecksumTurns[idx] == turn && _remoteChecksums[idx] != stateChecksum)
            {
                _desyncDetected = true;
                _desyncEvents.TryEnqueue(new LockstepDesyncEvent(turn, peer, stateChecksum, _remoteChecksums[idx]));
            }
        }
    }

    /// <summary>
    /// Re-broadcasts the latest redundant local command window and state checksum to all remote peers.
    /// </summary>
    public void BroadcastRecentCommands()
    {
        if (_nextLocalInputTurn <= (uint)InputDelayTurns && !_hasRecordedChecksum)
        {
            return;
        }

        var writer = new NetBitWriter(_sendScratch);
        writer.WriteByte(PacketTagLockstep);
        writer.WriteByte((byte)LocalPeerIndex);
        writer.WriteUInt32(_currentTurn);
        writer.WriteBool(_hasRecordedChecksum);
        if (_hasRecordedChecksum)
        {
            writer.WriteUInt32(_lastRecordedChecksumTurn);
            writer.WriteUInt32(_lastRecordedChecksum);
        }

        uint latestTurn = _nextLocalInputTurn > 0u ? _nextLocalInputTurn - 1u : 0u;
        uint minTurn = latestTurn + 1u > (uint)_redundantHistoryCount
            ? latestTurn + 1u - (uint)_redundantHistoryCount
            : 0u;

        // B8: Also start from the minimum peer-acknowledged turn so a peer lagging beyond
        // redundantHistoryCount always receives its missing turns and can recover cleanly.
        for (int peer = 0; peer < PeerCount; peer++)
        {
            if (peer == LocalPeerIndex)
            {
                continue;
            }

            if (_peerConnections[peer].IsValid && _peerAckedTurns[peer] < minTurn)
            {
                minTurn = _peerAckedTurns[peer];
            }
        }

        if (minTurn < (uint)InputDelayTurns)
        {
            minTurn = (uint)InputDelayTurns;
        }

        const int MaxCommandsPerPacket = 32;
        int remainingBits = (_sendScratch.Length * 8) - writer.BitPosition - 8;
        Span<byte> probeBuffer = stackalloc byte[256];
        int count = 0;
        for (uint t = minTurn; t < _nextLocalInputTurn && count < MaxCommandsPerPacket; t++)
        {
            int histSlot = (int)(t & (uint)_ringMask);
            if (_localHistoryValid[histSlot] && _localHistoryTurns[histSlot] == t)
            {
                var probe = new NetBitWriter(probeBuffer);
                probe.WriteUInt32(t);
                TCommand.Write(ref probe, in _localHistory[histSlot]);
                if (probe.Overflowed || probe.BitPosition > remainingBits)
                {
                    break;
                }

                remainingBits -= probe.BitPosition;
                count++;
            }
        }

        writer.WriteByte((byte)count);
        int written = 0;
        for (uint t = minTurn; t < _nextLocalInputTurn && written < count; t++)
        {
            int histSlot = (int)(t & (uint)_ringMask);
            if (_localHistoryValid[histSlot] && _localHistoryTurns[histSlot] == t)
            {
                writer.WriteUInt32(t);
                TCommand.Write(ref writer, in _localHistory[histSlot]);
                written++;
            }
        }

        if (writer.Overflowed)
        {
            return;
        }

        int bytes = writer.Flush();
        ReadOnlySpan<byte> payload = _sendScratch.AsSpan(0, bytes);

        for (int peer = 0; peer < PeerCount; peer++)
        {
            if (peer == LocalPeerIndex)
            {
                continue;
            }

            NetConnectionId connId = _peerConnections[peer];
            if (connId.IsValid)
            {
                _transport.TrySend(connId, NetChannelKind.Unreliable, payload);
            }
        }
    }

    /// <summary>
    /// Attempts to dequeue the next detected <see cref="LockstepDesyncEvent"/> without allocating.
    /// </summary>
    public bool TryDequeueDesync(out LockstepDesyncEvent desyncEvent) =>
        _desyncEvents.TryDequeue(out desyncEvent);

    /// <summary>
    /// Computes a deterministic 32-bit FNV-1a checksum over <paramref name="stateBytes"/> with zero allocations.
    /// </summary>
    public static uint ComputeChecksum(ReadOnlySpan<byte> stateBytes)
    {
        uint hash = 2166136261u;
        for (int i = 0; i < stateBytes.Length; i++)
        {
            hash ^= stateBytes[i];
            hash *= 16777619u;
        }

        return hash;
    }

    private void ProcessIncomingPacket(NetConnectionId senderConnectionId, ReadOnlySpan<byte> payload)
    {
        var reader = new NetBitReader(payload);
        if (!reader.TryReadByte(out byte tag) || tag != PacketTagLockstep)
        {
            return;
        }

        if (!reader.TryReadByte(out byte peerByte) || peerByte >= PeerCount || peerByte == LocalPeerIndex)
        {
            return;
        }

        int remotePeer = peerByte;

        // B7: Authenticate sender identity against the registered NetConnectionId for this peer.
        if (!senderConnectionId.IsValid || _peerConnections[remotePeer] != senderConnectionId)
        {
            return;
        }

        if (!reader.TryReadUInt32(out uint remoteCurrentTurn))
        {
            return;
        }

        if (remoteCurrentTurn > _peerAckedTurns[remotePeer])
        {
            _peerAckedTurns[remotePeer] = remoteCurrentTurn;
        }

        if (!reader.TryReadBool(out bool hasChecksum))
        {
            return;
        }

        if (hasChecksum)
        {
            if (!reader.TryReadUInt32(out uint checksumTurn) || !reader.TryReadUInt32(out uint remoteChecksum))
            {
                return;
            }

            RecordRemoteChecksum(checksumTurn, remotePeer, remoteChecksum);
        }

        if (!reader.TryReadByte(out byte count) || count > 32)
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            if (!reader.TryReadUInt32(out uint turn) || !TCommand.TryRead(ref reader, out TCommand cmd))
            {
                return;
            }

            if (turn >= _currentTurn && turn < _currentTurn + (uint)_ringCapacity)
            {
                StorePeerCommand(turn, remotePeer, in cmd);
            }
        }
    }

    private void StorePeerCommand(uint turn, int peerIndex, in TCommand command)
    {
        int slot = (int)(turn & (uint)_ringMask);
        if (_slotTurns[slot] != turn)
        {
            _slotTurns[slot] = turn;
            _receivedPeerMasks[slot] = 0u;
        }

        uint peerBit = 1u << peerIndex;
        int idx = slot * PeerCount + peerIndex;
        if ((_receivedPeerMasks[slot] & peerBit) != 0u)
        {
            // B7: First received command for (turn, peer) is immutable; a conflicting command
            // cannot overwrite it and immediately raises a desync event.
            TCommand existing = _commandRing[idx];
            TCommand incoming = command;
            ReadOnlySpan<byte> existingBytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref existing, 1));
            ReadOnlySpan<byte> incomingBytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref incoming, 1));
            if (!existingBytes.SequenceEqual(incomingBytes))
            {
                _desyncDetected = true;
                _desyncEvents.TryEnqueue(new LockstepDesyncEvent(
                    turn,
                    peerIndex,
                    ComputeChecksum(existingBytes),
                    ComputeChecksum(incomingBytes)));
            }

            return;
        }

        _commandRing[idx] = command;
        _receivedPeerMasks[slot] |= peerBit;
    }

    private void RecordRemoteChecksum(uint turn, int remotePeer, uint remoteChecksum)
    {
        int slot = (int)(turn & (uint)_ringMask);
        int idx = slot * PeerCount + remotePeer;
        _remoteChecksums[idx] = remoteChecksum;
        _remoteChecksumTurns[idx] = turn;
        _remoteChecksumValid[idx] = true;

        if (_localChecksumValid[slot] && _localChecksumTurns[slot] == turn && _localChecksums[slot] != remoteChecksum)
        {
            _desyncDetected = true;
            _desyncEvents.TryEnqueue(new LockstepDesyncEvent(turn, remotePeer, _localChecksums[slot], remoteChecksum));
        }
    }
}
