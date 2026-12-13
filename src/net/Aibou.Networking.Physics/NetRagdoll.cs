using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Single-entity replicated active ragdoll component holding root rigid-body state, up to 16 local limb rotations, per-limb dirty mask, muscle strength, control mode, and animation pose intent.
/// </summary>
public struct NetRagdoll : IEquatable<NetRagdoll>
{
    /// <summary>
    /// The maximum number of replicated limbs per ragdoll entity (16).
    /// </summary>
    public const int MaxLimbs = 16;

    /// <summary>The authoritative pelvis/root rigid-body state.</summary>
    public NetBodyState Root;

    /// <summary>Local limb rotations relative to each limb's parent bone (indices <c>0..LimbCount-1</c>).</summary>
    public NetRagdollLimbRotations Limbs;

    /// <summary>The number of active limbs in <see cref="Limbs"/> (0..16).</summary>
    public byte LimbCount;

    /// <summary>Bitmask of limbs modified relative to the baseline snapshot.</summary>
    public ushort LimbChangeMask;

    /// <summary>Global joint-drive muscle strength multiplier in [0, 1] (0 = knocked out / limp).</summary>
    public float MuscleStrength;

    /// <summary>The active ragdoll control mode.</summary>
    public RagdollMode Mode;

    /// <summary>The animation clip or pose-intent identifier driving mid-tier active ragdolls.</summary>
    public ushort AnimTargetId;

    /// <summary>Normalized animation phase in [0, 1].</summary>
    public float AnimTime;

    /// <summary>
    /// Gets the local rotation of limb <paramref name="index"/>.
    /// </summary>
    public readonly Quaternion GetLimbRotation(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, MaxLimbs);
        return Limbs[index];
    }

    /// <summary>
    /// Sets the local rotation of limb <paramref name="index"/> and marks its bit in <see cref="LimbChangeMask"/>.
    /// </summary>
    public void SetLimbRotation(int index, Quaternion rotation)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, MaxLimbs);
        Limbs[index] = rotation;
        LimbChangeMask |= (ushort)(1u << index);
        if (index + 1 > LimbCount)
        {
            LimbCount = (byte)(index + 1);
        }
    }

    /// <inheritdoc />
    public readonly bool Equals(NetRagdoll other)
    {
        if (!Root.Equals(other.Root) ||
            LimbCount != other.LimbCount ||
            !MuscleStrength.Equals(other.MuscleStrength) ||
            Mode != other.Mode ||
            AnimTargetId != other.AnimTargetId ||
            !AnimTime.Equals(other.AnimTime))
        {
            return false;
        }

        int count = System.Math.Min((int)LimbCount, MaxLimbs);
        for (int i = 0; i < count; i++)
        {
            if (!Limbs[i].Equals(other.Limbs[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is NetRagdoll other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Root);
        hash.Add(LimbCount);
        hash.Add(MuscleStrength);
        hash.Add(Mode);
        hash.Add(AnimTargetId);
        hash.Add(AnimTime);
        int count = System.Math.Min((int)LimbCount, MaxLimbs);
        for (int i = 0; i < count; i++)
        {
            hash.Add(Limbs[i]);
        }

        return hash.ToHashCode();
    }

    /// <summary>Determines whether two <see cref="NetRagdoll"/> values are equal.</summary>
    public static bool operator ==(NetRagdoll left, NetRagdoll right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="NetRagdoll"/> values are not equal.</summary>
    public static bool operator !=(NetRagdoll left, NetRagdoll right) => !left.Equals(right);
}
