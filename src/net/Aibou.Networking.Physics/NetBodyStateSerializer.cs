using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Serializes <see cref="NetBodyState"/> components using quantized world position, 32-bit smallest-three quaternion compression, quantized linear/angular velocities, and a 1-bit <see cref="NetBodyState.AtRest"/> flag with zero steady-state allocations.
/// </summary>
public sealed class NetBodyStateSerializer : INetComponentSerializer<NetBodyState>
{
    private const ulong PositionBit = 1UL << 0;
    private const ulong RotationBit = 1UL << 1;
    private const ulong LinearVelBit = 1UL << 2;
    private const ulong AngularVelBit = 1UL << 3;
    private const ulong AtRestBit = 1UL << 4;
    private const ulong SnapshotTickBit = 1UL << 5;
    private const ulong AllBits = PositionBit | RotationBit | LinearVelBit | AngularVelBit | AtRestBit | SnapshotTickBit;

    private readonly Vector3 _minLinearVel;
    private readonly Vector3 _maxLinearVel;
    private readonly Vector3 _minAngularVel;
    private readonly Vector3 _maxAngularVel;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetBodyStateSerializer"/> class.
    /// </summary>
    public NetBodyStateSerializer(
        Vector3? minPosition = null,
        Vector3? maxPosition = null,
        int positionBitsPerAxis = 20,
        int rotationBitsPerComponent = 10,
        float maxLinearVelocity = 64f,
        int linearVelocityBitsPerAxis = 12,
        float maxAngularVelocity = 32f,
        int angularVelocityBitsPerAxis = 11)
    {
        Vector3 min = minPosition ?? new Vector3(-2048f, -512f, -2048f);
        Vector3 max = maxPosition ?? new Vector3(2048f, 512f, 2048f);

        if (max.X <= min.X || max.Y <= min.Y || max.Z <= min.Z)
        {
            throw new ArgumentException("maxPosition must be strictly greater than minPosition on every axis.", nameof(maxPosition));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(positionBitsPerAxis, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(positionBitsPerAxis, 32);
        ArgumentOutOfRangeException.ThrowIfLessThan(rotationBitsPerComponent, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rotationBitsPerComponent, 20);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLinearVelocity);
        ArgumentOutOfRangeException.ThrowIfLessThan(linearVelocityBitsPerAxis, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(linearVelocityBitsPerAxis, 32);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAngularVelocity);
        ArgumentOutOfRangeException.ThrowIfLessThan(angularVelocityBitsPerAxis, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(angularVelocityBitsPerAxis, 32);

        MinPosition = min;
        MaxPosition = max;
        PositionBitsPerAxis = positionBitsPerAxis;
        RotationBitsPerComponent = rotationBitsPerComponent;
        MaxLinearVelocity = maxLinearVelocity;
        LinearVelocityBitsPerAxis = linearVelocityBitsPerAxis;
        MaxAngularVelocity = maxAngularVelocity;
        AngularVelocityBitsPerAxis = angularVelocityBitsPerAxis;

        _minLinearVel = new Vector3(-maxLinearVelocity);
        _maxLinearVel = new Vector3(maxLinearVelocity);
        _minAngularVel = new Vector3(-maxAngularVelocity);
        _maxAngularVel = new Vector3(maxAngularVelocity);
    }

    /// <summary>Gets the inclusive minimum world position bounds.</summary>
    public Vector3 MinPosition { get; }

    /// <summary>Gets the inclusive maximum world position bounds.</summary>
    public Vector3 MaxPosition { get; }

    /// <summary>Gets the quantization bit width per position axis.</summary>
    public int PositionBitsPerAxis { get; }

    /// <summary>Gets the quantization bit width per smallest-three quaternion component.</summary>
    public int RotationBitsPerComponent { get; }

    /// <summary>Gets the symmetric linear velocity clamp magnitude in meters per second.</summary>
    public float MaxLinearVelocity { get; }

    /// <summary>Gets the quantization bit width per linear velocity axis.</summary>
    public int LinearVelocityBitsPerAxis { get; }

    /// <summary>Gets the symmetric angular velocity clamp magnitude in radians per second.</summary>
    public float MaxAngularVelocity { get; }

    /// <summary>Gets the quantization bit width per angular velocity axis.</summary>
    public int AngularVelocityBitsPerAxis { get; }

    /// <inheritdoc />
    public string TypeName => "Aibou.Networking.Physics.NetBodyState";

    /// <inheritdoc />
    public int FieldCount => 6;

    /// <inheritdoc />
    public void Quantize(in NetBodyState source, out NetBodyState quantized)
    {
        Span<byte> scratch = stackalloc byte[48];
        var writer = new NetBitWriter(scratch);
        writer.WriteQuantizedVector3(source.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        writer.WriteSmallestThreeQuaternion(source.Rotation, RotationBitsPerComponent);
        writer.WriteQuantizedVector3(source.LinearVelocity, _minLinearVel, _maxLinearVel, LinearVelocityBitsPerAxis);
        writer.WriteQuantizedVector3(source.AngularVelocity, _minAngularVel, _maxAngularVel, AngularVelocityBitsPerAxis);
        writer.WriteBool(source.AtRest);
        int bytes = writer.Flush();

        var reader = new NetBitReader(scratch.Slice(0, bytes));
        Vector3 pos = reader.ReadQuantizedVector3(MinPosition, MaxPosition, PositionBitsPerAxis);
        Quaternion rot = reader.ReadSmallestThreeQuaternion(RotationBitsPerComponent);
        Vector3 linVel = reader.ReadQuantizedVector3(_minLinearVel, _maxLinearVel, LinearVelocityBitsPerAxis);
        Vector3 angVel = reader.ReadQuantizedVector3(_minAngularVel, _maxAngularVel, AngularVelocityBitsPerAxis);
        bool atRest = reader.ReadBool();
        quantized = new NetBodyState(pos, rot, linVel, angVel, atRest, source.SnapshotTick);
    }

    /// <inheritdoc />
    public ulong ComputeChangeMask(in NetBodyState current, in NetBodyState baseline)
    {
        ulong mask = 0;
        if (!current.Position.Equals(baseline.Position))
        {
            mask |= PositionBit;
        }

        if (!current.Rotation.Equals(baseline.Rotation))
        {
            mask |= RotationBit;
        }

        if (!current.LinearVelocity.Equals(baseline.LinearVelocity))
        {
            mask |= LinearVelBit;
        }

        if (!current.AngularVelocity.Equals(baseline.AngularVelocity))
        {
            mask |= AngularVelBit;
        }

        if (current.AtRest != baseline.AtRest)
        {
            mask |= AtRestBit;
        }

        if (current.SnapshotTick != baseline.SnapshotTick)
        {
            mask |= SnapshotTickBit;
        }

        return mask;
    }

    /// <inheritdoc />
    public void WriteDelta(ref NetBitWriter writer, in NetBodyState current, in NetBodyState baseline, ulong changeMask)
    {
        ulong masked = changeMask & AllBits;
        writer.WriteBits(masked, 6);

        if ((masked & PositionBit) != 0)
        {
            writer.WriteQuantizedVector3(current.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        }

        if ((masked & RotationBit) != 0)
        {
            writer.WriteSmallestThreeQuaternion(current.Rotation, RotationBitsPerComponent);
        }

        if ((masked & LinearVelBit) != 0)
        {
            writer.WriteQuantizedVector3(current.LinearVelocity, _minLinearVel, _maxLinearVel, LinearVelocityBitsPerAxis);
        }

        if ((masked & AngularVelBit) != 0)
        {
            writer.WriteQuantizedVector3(current.AngularVelocity, _minAngularVel, _maxAngularVel, AngularVelocityBitsPerAxis);
        }

        if ((masked & AtRestBit) != 0)
        {
            writer.WriteBool(current.AtRest);
        }

        if ((masked & SnapshotTickBit) != 0)
        {
            writer.WriteUInt32(current.SnapshotTick.Value);
        }
    }

    /// <inheritdoc />
    public bool TryReadDelta(ref NetBitReader reader, in NetBodyState baseline, out NetBodyState result)
    {
        if (!reader.TryReadBits(6, out ulong mask))
        {
            result = baseline;
            return false;
        }

        Vector3 pos = baseline.Position;
        Quaternion rot = baseline.Rotation;
        Vector3 linVel = baseline.LinearVelocity;
        Vector3 angVel = baseline.AngularVelocity;
        bool atRest = baseline.AtRest;
        NetTick snapshotTick = baseline.SnapshotTick;

        if ((mask & PositionBit) != 0 &&
            !reader.TryReadQuantizedVector3(MinPosition, MaxPosition, PositionBitsPerAxis, out pos))
        {
            result = baseline;
            return false;
        }

        if ((mask & RotationBit) != 0 &&
            !reader.TryReadSmallestThreeQuaternion(out rot, RotationBitsPerComponent))
        {
            result = baseline;
            return false;
        }

        if ((mask & LinearVelBit) != 0 &&
            !reader.TryReadQuantizedVector3(_minLinearVel, _maxLinearVel, LinearVelocityBitsPerAxis, out linVel))
        {
            result = baseline;
            return false;
        }

        if ((mask & AngularVelBit) != 0 &&
            !reader.TryReadQuantizedVector3(_minAngularVel, _maxAngularVel, AngularVelocityBitsPerAxis, out angVel))
        {
            result = baseline;
            return false;
        }

        if ((mask & AtRestBit) != 0 && !reader.TryReadBool(out atRest))
        {
            result = baseline;
            return false;
        }

        if ((mask & SnapshotTickBit) != 0)
        {
            if (!reader.TryReadUInt32(out uint rawTick))
            {
                result = baseline;
                return false;
            }

            snapshotTick = new NetTick(rawTick);
        }

        result = new NetBodyState(pos, rot, linVel, angVel, atRest, snapshotTick);
        return true;
    }
}
