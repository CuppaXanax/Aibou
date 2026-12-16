using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Serializes <see cref="NetRagdoll"/> components across three bandwidth tiers (<see cref="RagdollTier.Near"/>, <see cref="RagdollTier.Mid"/>, and <see cref="RagdollTier.Far"/>) using smallest-three quaternion compression and per-limb change masks with zero steady-state allocations.
/// </summary>
public sealed class NetRagdollSerializer : INetComponentSerializer<NetRagdoll>
{
    private const ulong RootPosBit = 1UL << 0;
    private const ulong RootRotBit = 1UL << 1;
    private const ulong RootLinVelBit = 1UL << 2;
    private const ulong RootAngVelBit = 1UL << 3;
    private const ulong RootAtRestBit = 1UL << 4;
    private const ulong ModeStrengthBit = 1UL << 5;
    private const ulong AnimBit = 1UL << 6;
    private const ulong LimbsBit = 1UL << 7;

    private readonly Vector3 _minLinearVel;
    private readonly Vector3 _maxLinearVel;
    private readonly Vector3 _minAngularVel;
    private readonly Vector3 _maxAngularVel;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetRagdollSerializer"/> class.
    /// </summary>
    /// <param name="minPosition">Inclusive minimum world position bounds.</param>
    /// <param name="maxPosition">Inclusive maximum world position bounds.</param>
    /// <param name="positionBitsPerAxis">Position bit width per axis for Near tier (defaults to 20).</param>
    /// <param name="limbRotationBitsPerComponent">Smallest-three bits per component for limb rotations (defaults to 10 for &lt; 0.002 rad precision; 9 gives 29-bit packing).</param>
    /// <param name="maxLinearVelocity">Symmetric linear velocity clamp in m/s (defaults to 64).</param>
    /// <param name="maxAngularVelocity">Symmetric angular velocity clamp in rad/s (defaults to 32).</param>
    public NetRagdollSerializer(
        Vector3? minPosition = null,
        Vector3? maxPosition = null,
        int positionBitsPerAxis = 20,
        int limbRotationBitsPerComponent = 10,
        float maxLinearVelocity = 64f,
        float maxAngularVelocity = 32f)
    {
        Vector3 min = minPosition ?? new Vector3(-2048f, -512f, -2048f);
        Vector3 max = maxPosition ?? new Vector3(2048f, 512f, 2048f);

        if (max.X <= min.X || max.Y <= min.Y || max.Z <= min.Z)
        {
            throw new ArgumentException("maxPosition must be strictly greater than minPosition on every axis.", nameof(maxPosition));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(positionBitsPerAxis, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(positionBitsPerAxis, 32);
        ArgumentOutOfRangeException.ThrowIfLessThan(limbRotationBitsPerComponent, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limbRotationBitsPerComponent, 20);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLinearVelocity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAngularVelocity);

        MinPosition = min;
        MaxPosition = max;
        PositionBitsPerAxis = positionBitsPerAxis;
        LimbRotationBitsPerComponent = limbRotationBitsPerComponent;
        MaxLinearVelocity = maxLinearVelocity;
        MaxAngularVelocity = maxAngularVelocity;

        _minLinearVel = new Vector3(-maxLinearVelocity);
        _maxLinearVel = new Vector3(maxLinearVelocity);
        _minAngularVel = new Vector3(-maxAngularVelocity);
        _maxAngularVel = new Vector3(maxAngularVelocity);
    }

    /// <summary>Gets the inclusive minimum world position bounds.</summary>
    public Vector3 MinPosition { get; }

    /// <summary>Gets the inclusive maximum world position bounds.</summary>
    public Vector3 MaxPosition { get; }

    /// <summary>Gets the Near-tier position bit width per axis.</summary>
    public int PositionBitsPerAxis { get; }

    /// <summary>Gets the smallest-three bit width per quaternion component for limbs.</summary>
    public int LimbRotationBitsPerComponent { get; }

    /// <summary>Gets the symmetric linear velocity clamp magnitude in m/s.</summary>
    public float MaxLinearVelocity { get; }

    /// <summary>Gets the symmetric angular velocity clamp magnitude in rad/s.</summary>
    public float MaxAngularVelocity { get; }

    /// <inheritdoc />
    public string TypeName => "Aibou.Networking.Physics.NetRagdoll";

    /// <inheritdoc />
    public int FieldCount => 8;

    /// <summary>
    /// Selects a <see cref="RagdollTier"/> from distance to the viewer with hysteresis to prevent tier-boundary thrashing.
    /// </summary>
    public static RagdollTier SelectTier(float distanceMeters, RagdollTier previousTier, bool isOwnerOrInteracting = false)
    {
        if (isOwnerOrInteracting)
        {
            return RagdollTier.Near;
        }

        return previousTier switch
        {
            RagdollTier.Near => distanceMeters > 17f ? (distanceMeters > 43f ? RagdollTier.Far : RagdollTier.Mid) : RagdollTier.Near,
            RagdollTier.Mid => distanceMeters < 13f ? RagdollTier.Near : (distanceMeters > 43f ? RagdollTier.Far : RagdollTier.Mid),
            _ => distanceMeters < 13f ? RagdollTier.Near : (distanceMeters < 37f ? RagdollTier.Mid : RagdollTier.Far)
        };
    }

    /// <inheritdoc />
    public void Quantize(in NetRagdoll source, out NetRagdoll quantized)
    {
        Span<byte> scratch = stackalloc byte[160];
        var writer = new NetBitWriter(scratch);
        writer.WriteQuantizedVector3(in source.Root.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        writer.WriteSmallestThreeQuaternion(in source.Root.Rotation, 10);
        writer.WriteQuantizedVector3(in source.Root.LinearVelocity, in _minLinearVel, in _maxLinearVel, 12);
        writer.WriteQuantizedVector3(in source.Root.AngularVelocity, in _minAngularVel, in _maxAngularVel, 11);
        writer.WriteBool(source.Root.AtRest);
        writer.WriteQuantizedFloat(source.MuscleStrength, 0f, 1f, 6);
        writer.WriteQuantizedFloat(source.AnimTime, 0f, 1f, 8);

        int count = System.Math.Min((int)source.LimbCount, NetRagdoll.MaxLimbs);
        for (int i = 0; i < count; i++)
        {
            Quaternion limb = source.Limbs[i];
            writer.WriteSmallestThreeQuaternion(in limb, LimbRotationBitsPerComponent);
        }

        int bytes = writer.Flush();
        var reader = new NetBitReader(scratch.Slice(0, bytes));
        Vector3 pos = reader.ReadQuantizedVector3(MinPosition, MaxPosition, PositionBitsPerAxis);
        Quaternion rot = reader.ReadSmallestThreeQuaternion(10);
        Vector3 linVel = reader.ReadQuantizedVector3(in _minLinearVel, in _maxLinearVel, 12);
        Vector3 angVel = reader.ReadQuantizedVector3(in _minAngularVel, in _maxAngularVel, 11);
        bool atRest = reader.ReadBool();
        float muscle = reader.ReadQuantizedFloat(0f, 1f, 6);
        float animTime = reader.ReadQuantizedFloat(0f, 1f, 8);

        quantized = new NetRagdoll
        {
            Root = new NetBodyState(pos, rot, linVel, angVel, atRest, source.Root.SnapshotTick),
            LimbCount = (byte)count,
            LimbChangeMask = source.LimbChangeMask,
            MuscleStrength = muscle,
            Mode = source.Mode,
            AnimTargetId = source.AnimTargetId,
            AnimTime = animTime
        };

        for (int i = 0; i < count; i++)
        {
            quantized.Limbs[i] = reader.ReadSmallestThreeQuaternion(LimbRotationBitsPerComponent);
        }
    }

    /// <inheritdoc />
    public ulong ComputeChangeMask(in NetRagdoll current, in NetRagdoll baseline)
    {
        if (current.Root.AtRest && baseline.Root.AtRest &&
            current.Root.Position.Equals(baseline.Root.Position) &&
            current.Root.Rotation.Equals(baseline.Root.Rotation) &&
            current.Mode == baseline.Mode &&
            current.MuscleStrength.Equals(baseline.MuscleStrength) &&
            current.AnimTargetId == baseline.AnimTargetId &&
            current.AnimTime.Equals(baseline.AnimTime) &&
            ComputeLimbChangeMask(in current, in baseline) == 0)
        {
            return 0UL;
        }

        ulong mask = 0;
        if (!current.Root.Position.Equals(baseline.Root.Position))
        {
            mask |= RootPosBit;
        }

        if (!current.Root.Rotation.Equals(baseline.Root.Rotation))
        {
            mask |= RootRotBit;
        }

        if (!current.Root.LinearVelocity.Equals(baseline.Root.LinearVelocity))
        {
            mask |= RootLinVelBit;
        }

        if (!current.Root.AngularVelocity.Equals(baseline.Root.AngularVelocity))
        {
            mask |= RootAngVelBit;
        }

        if (current.Root.AtRest != baseline.Root.AtRest)
        {
            mask |= RootAtRestBit;
        }

        if (current.Mode != baseline.Mode || !current.MuscleStrength.Equals(baseline.MuscleStrength))
        {
            mask |= ModeStrengthBit;
        }

        if (current.AnimTargetId != baseline.AnimTargetId || !current.AnimTime.Equals(baseline.AnimTime))
        {
            mask |= AnimBit;
        }

        if (ComputeLimbChangeMask(in current, in baseline) != 0)
        {
            mask |= LimbsBit;
        }

        return mask;
    }

    /// <summary>
    /// Computes the 16-bit per-limb dirty mask between <paramref name="current"/> and <paramref name="baseline"/>.
    /// </summary>
    public static ushort ComputeLimbChangeMask(in NetRagdoll current, in NetRagdoll baseline)
    {
        int count = System.Math.Min((int)current.LimbCount, NetRagdoll.MaxLimbs);
        ushort limbMask = 0;
        for (int i = 0; i < count; i++)
        {
            if (i >= baseline.LimbCount || !current.Limbs[i].Equals(baseline.Limbs[i]))
            {
                limbMask |= (ushort)(1u << i);
            }
        }

        return limbMask;
    }

    /// <inheritdoc />
    public void WriteDelta(ref NetBitWriter writer, in NetRagdoll current, in NetRagdoll baseline, ulong changeMask)
    {
        WriteTieredDelta(ref writer, RagdollTier.Near, in current, in baseline, changeMask);
    }

    /// <inheritdoc />
    public bool TryReadDelta(ref NetBitReader reader, in NetRagdoll baseline, out NetRagdoll result)
    {
        return TryReadTieredDelta(ref reader, RagdollTier.Near, in baseline, out result);
    }

    /// <summary>
    /// Writes a tier-specific delta payload for <paramref name="current"/> relative to <paramref name="baseline"/>.
    /// Encodes an explicit 1-bit idle-<c>AtRest</c> flag so ragdoll deltas can be safely embedded mid-stream.
    /// </summary>
    public void WriteTieredDelta(ref NetBitWriter writer, RagdollTier tier, in NetRagdoll current, in NetRagdoll baseline)
    {
        ulong changeMask = ComputeChangeMask(in current, in baseline);
        WriteTieredDelta(ref writer, tier, in current, in baseline, changeMask);
    }

    private void WriteTieredDelta(ref NetBitWriter writer, RagdollTier tier, in NetRagdoll current, in NetRagdoll baseline, ulong changeMask)
    {
        if (changeMask == 0UL && current.Root.AtRest && baseline.Root.AtRest)
        {
            writer.WriteBool(true);
            return;
        }

        writer.WriteBool(false);
        switch (tier)
        {
            case RagdollTier.Far:
                WriteFarDelta(ref writer, in current, changeMask);
                break;
            case RagdollTier.Mid:
                WriteMidDelta(ref writer, in current, changeMask);
                break;
            default:
                WriteNearDelta(ref writer, in current, in baseline, changeMask);
                break;
        }
    }

    /// <summary>
    /// Attempts to read a tier-specific delta payload relative to <paramref name="baseline"/>.
    /// </summary>
    public bool TryReadTieredDelta(ref NetBitReader reader, RagdollTier tier, in NetRagdoll baseline, out NetRagdoll result)
    {
        if (!reader.TryReadBool(out bool isIdleAtRest))
        {
            result = baseline;
            return false;
        }

        if (isIdleAtRest)
        {
            result = baseline;
            return true;
        }

        return tier switch
        {
            RagdollTier.Far => TryReadFarDelta(ref reader, in baseline, out result),
            RagdollTier.Mid => TryReadMidDelta(ref reader, in baseline, out result),
            _ => TryReadNearDelta(ref reader, in baseline, out result)
        };
    }

    private void WriteFarDelta(ref NetBitWriter writer, in NetRagdoll current, ulong changeMask)
    {
        bool posDirty = (changeMask & RootPosBit) != 0;
        bool rotDirty = (changeMask & RootRotBit) != 0;
        bool atRestDirty = (changeMask & RootAtRestBit) != 0;

        writer.WriteBool(posDirty);
        writer.WriteBool(rotDirty);
        writer.WriteBool(atRestDirty);

        if (posDirty)
        {
            // 3 × 19 = 57 bits (plus 32-bit rot + 3 flags = 92 bits = 12 B worst-case).
            writer.WriteQuantizedVector3(in current.Root.Position, MinPosition, MaxPosition, 19);
        }

        if (rotDirty)
        {
            writer.WriteSmallestThreeQuaternion(in current.Root.Rotation, 10);
        }

        if (atRestDirty)
        {
            writer.WriteBool(current.Root.AtRest);
        }
    }

    private bool TryReadFarDelta(ref NetBitReader reader, in NetRagdoll baseline, out NetRagdoll result)
    {
        result = baseline;
        if (!reader.TryReadBool(out bool posDirty) ||
            !reader.TryReadBool(out bool rotDirty) ||
            !reader.TryReadBool(out bool atRestDirty))
        {
            return false;
        }

        if (posDirty && !reader.TryReadQuantizedVector3(MinPosition, MaxPosition, 19, out result.Root.Position))
        {
            return false;
        }

        if (rotDirty && !reader.TryReadSmallestThreeQuaternion(out result.Root.Rotation, 10))
        {
            return false;
        }

        if (atRestDirty && !reader.TryReadBool(out result.Root.AtRest))
        {
            return false;
        }

        return true;
    }

    private void WriteMidDelta(ref NetBitWriter writer, in NetRagdoll current, ulong changeMask)
    {
        ulong midMask = changeMask & (RootPosBit | RootRotBit | RootLinVelBit | RootAtRestBit | ModeStrengthBit | AnimBit);
        writer.WriteBits(midMask, 7);

        if ((midMask & RootPosBit) != 0)
        {
            writer.WriteQuantizedVector3(in current.Root.Position, MinPosition, MaxPosition, 19);
        }

        if ((midMask & RootRotBit) != 0)
        {
            writer.WriteSmallestThreeQuaternion(in current.Root.Rotation, 10);
        }

        if ((midMask & RootLinVelBit) != 0)
        {
            writer.WriteQuantizedVector3(in current.Root.LinearVelocity, in _minLinearVel, in _maxLinearVel, 11);
        }

        if ((midMask & RootAtRestBit) != 0)
        {
            writer.WriteBool(current.Root.AtRest);
        }

        if ((midMask & ModeStrengthBit) != 0)
        {
            writer.WriteBits((ulong)current.Mode, 3);
            writer.WriteQuantizedFloat(current.MuscleStrength, 0f, 1f, 6);
        }

        if ((midMask & AnimBit) != 0)
        {
            writer.WriteUInt16(current.AnimTargetId);
            writer.WriteQuantizedFloat(current.AnimTime, 0f, 1f, 8);
        }
    }

    private bool TryReadMidDelta(ref NetBitReader reader, in NetRagdoll baseline, out NetRagdoll result)
    {
        result = baseline;
        if (!reader.TryReadBits(7, out ulong midMask))
        {
            return false;
        }

        if ((midMask & RootPosBit) != 0 &&
            !reader.TryReadQuantizedVector3(MinPosition, MaxPosition, 19, out result.Root.Position))
        {
            return false;
        }

        if ((midMask & RootRotBit) != 0 &&
            !reader.TryReadSmallestThreeQuaternion(out result.Root.Rotation, 10))
        {
            return false;
        }

        if ((midMask & RootLinVelBit) != 0 &&
            !reader.TryReadQuantizedVector3(in _minLinearVel, in _maxLinearVel, 11, out result.Root.LinearVelocity))
        {
            return false;
        }

        if ((midMask & RootAtRestBit) != 0 &&
            !reader.TryReadBool(out result.Root.AtRest))
        {
            return false;
        }

        if ((midMask & ModeStrengthBit) != 0)
        {
            if (!reader.TryReadBits(3, out ulong modeBits) ||
                modeBits > (ulong)RagdollMode.GetUp ||
                !reader.TryReadQuantizedFloat(0f, 1f, 6, out result.MuscleStrength))
            {
                return false;
            }

            result.Mode = (RagdollMode)modeBits;
        }

        if ((midMask & AnimBit) != 0)
        {
            if (!reader.TryReadUInt16(out result.AnimTargetId) ||
                !reader.TryReadQuantizedFloat(0f, 1f, 8, out result.AnimTime))
            {
                return false;
            }
        }

        return true;
    }

    private void WriteNearDelta(ref NetBitWriter writer, in NetRagdoll current, in NetRagdoll baseline, ulong changeMask)
    {
        ushort limbMask = (changeMask & LimbsBit) != 0 ? ComputeLimbChangeMask(in current, in baseline) : (ushort)0;
        ulong effectiveMask = changeMask & 0xFFUL;
        if (limbMask == 0)
        {
            effectiveMask &= ~LimbsBit;
        }

        writer.WriteBits(effectiveMask, 8);

        if ((effectiveMask & RootPosBit) != 0)
        {
            writer.WriteQuantizedVector3(in current.Root.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        }

        if ((effectiveMask & RootRotBit) != 0)
        {
            writer.WriteSmallestThreeQuaternion(in current.Root.Rotation, 10);
        }

        if ((effectiveMask & RootLinVelBit) != 0)
        {
            writer.WriteQuantizedVector3(in current.Root.LinearVelocity, in _minLinearVel, in _maxLinearVel, 12);
        }

        if ((effectiveMask & RootAngVelBit) != 0)
        {
            writer.WriteQuantizedVector3(in current.Root.AngularVelocity, in _minAngularVel, in _maxAngularVel, 11);
        }

        if ((effectiveMask & RootAtRestBit) != 0)
        {
            writer.WriteBool(current.Root.AtRest);
        }

        if ((effectiveMask & ModeStrengthBit) != 0)
        {
            writer.WriteBits((ulong)current.Mode, 3);
            writer.WriteQuantizedFloat(current.MuscleStrength, 0f, 1f, 6);
        }

        if ((effectiveMask & AnimBit) != 0)
        {
            writer.WriteUInt16(current.AnimTargetId);
            writer.WriteQuantizedFloat(current.AnimTime, 0f, 1f, 8);
        }

        if ((effectiveMask & LimbsBit) != 0)
        {
            writer.WriteUInt16(limbMask);
            int count = System.Math.Min((int)current.LimbCount, NetRagdoll.MaxLimbs);
            for (int i = 0; i < count; i++)
            {
                if ((limbMask & (1u << i)) != 0)
                {
                    Quaternion limb = current.Limbs[i];
                    writer.WriteSmallestThreeQuaternion(in limb, LimbRotationBitsPerComponent);
                }
            }
        }
    }

    private bool TryReadNearDelta(ref NetBitReader reader, in NetRagdoll baseline, out NetRagdoll result)
    {
        result = baseline;
        if (!reader.TryReadBits(8, out ulong mask))
        {
            return false;
        }

        if ((mask & RootPosBit) != 0 &&
            !reader.TryReadQuantizedVector3(MinPosition, MaxPosition, PositionBitsPerAxis, out result.Root.Position))
        {
            return false;
        }

        if ((mask & RootRotBit) != 0 &&
            !reader.TryReadSmallestThreeQuaternion(out result.Root.Rotation, 10))
        {
            return false;
        }

        if ((mask & RootLinVelBit) != 0 &&
            !reader.TryReadQuantizedVector3(in _minLinearVel, in _maxLinearVel, 12, out result.Root.LinearVelocity))
        {
            return false;
        }

        if ((mask & RootAngVelBit) != 0 &&
            !reader.TryReadQuantizedVector3(in _minAngularVel, in _maxAngularVel, 11, out result.Root.AngularVelocity))
        {
            return false;
        }

        if ((mask & RootAtRestBit) != 0 &&
            !reader.TryReadBool(out result.Root.AtRest))
        {
            return false;
        }

        if ((mask & ModeStrengthBit) != 0)
        {
            if (!reader.TryReadBits(3, out ulong modeBits) ||
                modeBits > (ulong)RagdollMode.GetUp ||
                !reader.TryReadQuantizedFloat(0f, 1f, 6, out result.MuscleStrength))
            {
                return false;
            }

            result.Mode = (RagdollMode)modeBits;
        }

        if ((mask & AnimBit) != 0)
        {
            if (!reader.TryReadUInt16(out result.AnimTargetId) ||
                !reader.TryReadQuantizedFloat(0f, 1f, 8, out result.AnimTime))
            {
                return false;
            }
        }

        result.LimbChangeMask = 0;
        if ((mask & LimbsBit) != 0)
        {
            if (!reader.TryReadUInt16(out ushort limbMask))
            {
                return false;
            }

            result.LimbChangeMask = limbMask;
            for (int i = 0; i < NetRagdoll.MaxLimbs; i++)
            {
                if ((limbMask & (1u << i)) != 0)
                {
                    if (!reader.TryReadSmallestThreeQuaternion(out Quaternion limbRot, LimbRotationBitsPerComponent))
                    {
                        return false;
                    }

                    result.Limbs[i] = limbRot;
                    if (i + 1 > result.LimbCount)
                    {
                        result.LimbCount = (byte)(i + 1);
                    }
                }
            }
        }

        return true;
    }
}
