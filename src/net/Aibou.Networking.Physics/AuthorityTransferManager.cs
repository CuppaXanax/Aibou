using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Coordinates epoch-fenced temporary co-op physics ownership (<c>RequestAuthority</c> → <c>Grant(epoch)</c> / <c>Deny</c> → <c>Release</c>) with server-side speed, acceleration, teleport, and world-bounds validation, rejecting any stale-epoch upstream state update.
/// </summary>
public sealed class AuthorityTransferManager
{
    private readonly AuthorityValidationOptions _options;
    private readonly Dictionary<uint, Entry> _entries;
    private readonly List<uint> _scratchKeys;

    private long _rejectedStaleEpochCount;
    private long _revokedViolationCount;
    private long _deniedContentionCount;

    private struct Entry
    {
        public NetConnectionId Owner;
        public uint Epoch;
        public NetTick GrantedTick;
        public NetTick LastUpdateTick;
        public NetTick LastSnapshotTick;
        public bool HasSnapshotTick;
        public NetBodyState LastValidatedState;
        public bool HasValidatedState;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AuthorityTransferManager"/> class.
    /// </summary>
    /// <param name="options">Optional validation bounds; uses default <see cref="AuthorityValidationOptions"/> when <see langword="null"/>.</param>
    /// <param name="initialCapacity">Initial entity capacity to preallocate without steady-state growth.</param>
    public AuthorityTransferManager(AuthorityValidationOptions? options = null, int initialCapacity = 128)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialCapacity);
        _options = options ?? new AuthorityValidationOptions();
        _entries = new Dictionary<uint, Entry>(initialCapacity);
        _scratchKeys = new List<uint>(initialCapacity);
    }

    /// <summary>
    /// Gets the validation options enforced on upstream client state updates.
    /// </summary>
    public AuthorityValidationOptions Options => _options;

    /// <summary>
    /// Gets the number of upstream state updates rejected due to a stale epoch or non-owner sender.
    /// </summary>
    public long RejectedStaleEpochCount => _rejectedStaleEpochCount;

    /// <summary>
    /// Gets the number of client authority grants revoked due to speed, acceleration, teleport, or bounds violations.
    /// </summary>
    public long RevokedViolationCount => _revokedViolationCount;

    /// <summary>
    /// Gets the number of authority requests denied due to contention with an active owner.
    /// </summary>
    public long DeniedContentionCount => _deniedContentionCount;

    /// <summary>
    /// Requests temporary client authority over <paramref name="entityId"/> at <paramref name="currentTick"/>.
    /// If the entity is currently server-owned, grants authority with an incremented fencing epoch; if another client already holds authority (including on the same tick), denies the request.
    /// </summary>
    public AuthorityTransferResult RequestAuthority(NetEntityId entityId, NetConnectionId requester, NetTick currentTick) =>
        RequestAuthorityCore(entityId, requester, currentTick, hasInitialState: false, default);

    /// <summary>
    /// Requests temporary client authority over <paramref name="entityId"/> at <paramref name="currentTick"/>, seeding the server's authoritative <paramref name="initialState"/> so the very first client update after grant is validated against teleport and acceleration limits.
    /// </summary>
    public AuthorityTransferResult RequestAuthority(
        NetEntityId entityId,
        NetConnectionId requester,
        NetTick currentTick,
        in NetBodyState initialState) =>
        RequestAuthorityCore(entityId, requester, currentTick, hasInitialState: true, in initialState);

    private AuthorityTransferResult RequestAuthorityCore(
        NetEntityId entityId,
        NetConnectionId requester,
        NetTick currentTick,
        bool hasInitialState,
        in NetBodyState initialState)
    {
        if (!entityId.IsValid)
        {
            return new AuthorityTransferResult(AuthorityTransferDecision.DeniedInvalidEntity, entityId, NetConnectionId.Invalid, 0u);
        }

        if (!requester.IsValid)
        {
            return new AuthorityTransferResult(AuthorityTransferDecision.DeniedInvalidRequester, entityId, NetConnectionId.Invalid, 0u);
        }

        _entries.TryGetValue(entityId.RawValue, out Entry entry);

        if (entry.Owner.IsValid)
        {
            if (entry.Owner == requester)
            {
                entry.LastUpdateTick = currentTick;
                _entries[entityId.RawValue] = entry;
                return new AuthorityTransferResult(AuthorityTransferDecision.Granted, entityId, entry.Owner, entry.Epoch);
            }

            _deniedContentionCount++;
            return new AuthorityTransferResult(AuthorityTransferDecision.DeniedContested, entityId, entry.Owner, entry.Epoch);
        }

        uint nextEpoch = entry.Epoch + 1u;
        if (nextEpoch == 0u)
        {
            nextEpoch = 1u;
        }

        entry.Owner = requester;
        entry.Epoch = nextEpoch;
        entry.GrantedTick = currentTick;
        entry.LastUpdateTick = currentTick;
        entry.HasSnapshotTick = false;
        entry.LastSnapshotTick = default;
        entry.HasValidatedState = hasInitialState;
        entry.LastValidatedState = hasInitialState ? initialState : default;
        _entries[entityId.RawValue] = entry;

        return new AuthorityTransferResult(AuthorityTransferDecision.Granted, entityId, requester, nextEpoch);
    }

    /// <summary>
    /// Releases client authority over <paramref name="entityId"/> back to the server, incrementing the fencing epoch so any in-flight stale packets from the previous owner are rejected.
    /// </summary>
    public bool ReleaseAuthority(NetEntityId entityId, NetConnectionId owner, uint epoch)
    {
        if (!entityId.IsValid || !owner.IsValid || !_entries.TryGetValue(entityId.RawValue, out Entry entry))
        {
            return false;
        }

        if (entry.Owner != owner || entry.Epoch != epoch)
        {
            _rejectedStaleEpochCount++;
            return false;
        }

        RevokeInternal(entityId.RawValue, ref entry);
        return true;
    }

    /// <summary>
    /// Validates an upstream <see cref="NetBodyState"/> submitted by <paramref name="sender"/> for <paramref name="entityId"/> at <paramref name="epoch"/>.
    /// Rejects stale epochs or non-owners, and revokes authority on speed, acceleration, teleport, or world-bounds violations.
    /// </summary>
    public bool TryValidateStateUpdate(
        NetEntityId entityId,
        NetConnectionId sender,
        uint epoch,
        in NetBodyState state,
        NetTick currentTick,
        float fixedDeltaTime,
        out bool authorityRevoked)
    {
        authorityRevoked = false;

        if (!entityId.IsValid || !sender.IsValid || !_entries.TryGetValue(entityId.RawValue, out Entry entry))
        {
            _rejectedStaleEpochCount++;
            return false;
        }

        if (!entry.Owner.IsValid || entry.Owner != sender || entry.Epoch != epoch)
        {
            _rejectedStaleEpochCount++;
            return false;
        }

        // B9: Enforce strictly monotonic SnapshotTick within an epoch to reject stale out-of-order updates.
        if (entry.HasSnapshotTick && state.SnapshotTick.Difference(entry.LastSnapshotTick) <= 0)
        {
            _rejectedStaleEpochCount++;
            return false;
        }

        if (!IsStateWithinBounds(in state, in entry, currentTick, fixedDeltaTime))
        {
            RevokeInternal(entityId.RawValue, ref entry);
            _revokedViolationCount++;
            authorityRevoked = true;
            return false;
        }

        entry.LastUpdateTick = currentTick;
        entry.LastSnapshotTick = state.SnapshotTick;
        entry.HasSnapshotTick = true;
        entry.LastValidatedState = state;
        entry.HasValidatedState = true;

        if (state.AtRest)
        {
            RevokeInternal(entityId.RawValue, ref entry);
            return true;
        }

        _entries[entityId.RawValue] = entry;
        return true;
    }

    /// <summary>
    /// Revokes all active authority grants held by <paramref name="owner"/> (for example when a peer disconnects so a reused <see cref="NetConnectionId"/> cannot inherit stale grants).
    /// </summary>
    /// <returns>The number of grants revoked.</returns>
    public int RevokeAllForOwner(NetConnectionId owner)
    {
        if (!owner.IsValid)
        {
            return 0;
        }

        _scratchKeys.Clear();
        foreach (KeyValuePair<uint, Entry> kv in _entries)
        {
            if (kv.Value.Owner == owner)
            {
                _scratchKeys.Add(kv.Key);
            }
        }

        for (int i = 0; i < _scratchKeys.Count; i++)
        {
            uint key = _scratchKeys[i];
            if (_entries.TryGetValue(key, out Entry entry))
            {
                RevokeInternal(key, ref entry);
            }
        }

        return _scratchKeys.Count;
    }

    /// <summary>
    /// Returns the current owner and fencing epoch for <paramref name="entityId"/>.
    /// </summary>
    public void GetAuthority(NetEntityId entityId, out NetConnectionId owner, out uint epoch)
    {
        if (entityId.IsValid && _entries.TryGetValue(entityId.RawValue, out Entry entry))
        {
            owner = entry.Owner;
            epoch = entry.Epoch;
            return;
        }

        owner = NetConnectionId.Invalid;
        epoch = 0u;
    }

    /// <summary>
    /// Expires any client authority grants that have exceeded <see cref="AuthorityValidationOptions.InactivityTimeoutTicks"/>.
    /// </summary>
    public void TickTimeouts(NetTick currentTick)
    {
        _scratchKeys.Clear();
        foreach (KeyValuePair<uint, Entry> kv in _entries)
        {
            Entry entry = kv.Value;
            if (!entry.Owner.IsValid)
            {
                continue;
            }

            int elapsed = currentTick.Difference(entry.LastUpdateTick);
            if (elapsed >= (int)_options.InactivityTimeoutTicks)
            {
                _scratchKeys.Add(kv.Key);
            }
        }

        for (int i = 0; i < _scratchKeys.Count; i++)
        {
            uint key = _scratchKeys[i];
            if (_entries.TryGetValue(key, out Entry entry))
            {
                RevokeInternal(key, ref entry);
            }
        }
    }

    private void RevokeInternal(uint key, ref Entry entry)
    {
        uint nextEpoch = entry.Epoch + 1u;
        if (nextEpoch == 0u)
        {
            nextEpoch = 1u;
        }

        entry.Owner = NetConnectionId.Invalid;
        entry.Epoch = nextEpoch;
        entry.HasValidatedState = false;
        entry.HasSnapshotTick = false;
        entry.LastSnapshotTick = default;
        _entries[key] = entry;
    }

    private bool IsStateWithinBounds(in NetBodyState state, in Entry entry, NetTick currentTick, float fixedDeltaTime)
    {
        if (!IsFinite(state.Position) ||
            !IsFinite(state.LinearVelocity) ||
            !IsFinite(state.AngularVelocity) ||
            !IsValidUnitQuaternion(state.Rotation))
        {
            return false;
        }

        Vector3 min = _options.WorldMin;
        Vector3 max = _options.WorldMax;
        if (state.Position.X < min.X || state.Position.X > max.X ||
            state.Position.Y < min.Y || state.Position.Y > max.Y ||
            state.Position.Z < min.Z || state.Position.Z > max.Z)
        {
            return false;
        }

        float maxLinSq = _options.MaxLinearSpeed * _options.MaxLinearSpeed;
        if (state.LinearVelocity.LengthSquared() > maxLinSq)
        {
            return false;
        }

        float maxAngSq = _options.MaxAngularSpeed * _options.MaxAngularSpeed;
        if (state.AngularVelocity.LengthSquared() > maxAngSq)
        {
            return false;
        }

        if (entry.HasValidatedState)
        {
            int tickDelta = System.Math.Max(1, currentTick.Difference(entry.LastUpdateTick));
            float dt = System.Math.Max(1e-4f, tickDelta * fixedDeltaTime);
            float maxDist = _options.MaxLinearSpeed * dt + _options.TeleportSlackMeters;
            if (Vector3.DistanceSquared(state.Position, entry.LastValidatedState.Position) > maxDist * maxDist)
            {
                return false;
            }

            float maxDeltaV = _options.MaxLinearAcceleration * dt + 1.0f;
            if (Vector3.DistanceSquared(state.LinearVelocity, entry.LastValidatedState.LinearVelocity) > maxDeltaV * maxDeltaV)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool IsValidUnitQuaternion(Quaternion q)
    {
        if (!float.IsFinite(q.X) || !float.IsFinite(q.Y) || !float.IsFinite(q.Z) || !float.IsFinite(q.W))
        {
            return false;
        }

        float lenSq = q.LengthSquared();
        return MathF.Abs(lenSq - 1f) <= 0.05f;
    }
}
