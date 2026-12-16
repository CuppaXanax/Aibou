using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Serializes <see cref="NetTransform3D"/> components using per-axis quantized position and 32-bit smallest-three quaternion compression.
/// </summary>
public sealed class NetTransform3DSerializer : INetComponentSerializer<NetTransform3D>
{
    private const ulong PositionBit = 1UL << 0;
    private const ulong RotationBit = 1UL << 1;
    private const float InvSqrt2 = 0.7071067811865475f;

    private readonly double _posMaxInteger;
    private readonly double _posInvRangeX;
    private readonly double _posInvRangeY;
    private readonly double _posInvRangeZ;
    private readonly double _posStepX;
    private readonly double _posStepY;
    private readonly double _posStepZ;
    private readonly double _rotMaxInteger;
    private readonly double _rotInvRange;
    private readonly double _rotStep;
    private readonly Quaternion _identityQuantized;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetTransform3DSerializer"/> class.
    /// </summary>
    /// <param name="minPosition">The inclusive minimum world position bounds.</param>
    /// <param name="maxPosition">The inclusive maximum world position bounds.</param>
    /// <param name="positionBitsPerAxis">The quantization bit width per position axis (1..32). Defaults to 20.</param>
    /// <param name="rotationBitsPerComponent">The quantization bit width for each of the three smallest quaternion components (2..20). Defaults to 10 (32 bits total).</param>
    public NetTransform3DSerializer(
        Vector3? minPosition = null,
        Vector3? maxPosition = null,
        int positionBitsPerAxis = 20,
        int rotationBitsPerComponent = 10)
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

        MinPosition = min;
        MaxPosition = max;
        PositionBitsPerAxis = positionBitsPerAxis;
        RotationBitsPerComponent = rotationBitsPerComponent;

        _posMaxInteger = positionBitsPerAxis == 32 ? uint.MaxValue : (double)((1UL << positionBitsPerAxis) - 1UL);
        double rangeX = (double)max.X - min.X;
        double rangeY = (double)max.Y - min.Y;
        double rangeZ = (double)max.Z - min.Z;
        _posInvRangeX = _posMaxInteger / rangeX;
        _posInvRangeY = _posMaxInteger / rangeY;
        _posInvRangeZ = _posMaxInteger / rangeZ;
        _posStepX = rangeX / _posMaxInteger;
        _posStepY = rangeY / _posMaxInteger;
        _posStepZ = rangeZ / _posMaxInteger;

        _rotMaxInteger = (double)((1UL << rotationBitsPerComponent) - 1UL);
        const double rotRange = 2.0 * InvSqrt2;
        _rotInvRange = _rotMaxInteger / rotRange;
        _rotStep = rotRange / _rotMaxInteger;

        float zeroD = QuantizeRotComponent(0f, out _);
        float w = MathF.Sqrt(System.Math.Max(0f, 1f - 3f * zeroD * zeroD));
        var idQ = new Quaternion(zeroD, zeroD, zeroD, w);
        float idLenSq = idQ.X * idQ.X + idQ.Y * idQ.Y + idQ.Z * idQ.Z + idQ.W * idQ.W;
        float idInvLen = 1.0f / MathF.Sqrt(idLenSq);
        _identityQuantized = new Quaternion(idQ.X * idInvLen, idQ.Y * idInvLen, idQ.Z * idInvLen, idQ.W * idInvLen);
    }

    /// <summary>
    /// Gets the inclusive minimum world position bounds.
    /// </summary>
    public Vector3 MinPosition { get; }

    /// <summary>
    /// Gets the inclusive maximum world position bounds.
    /// </summary>
    public Vector3 MaxPosition { get; }

    /// <summary>
    /// Gets the quantization bit width per position axis.
    /// </summary>
    public int PositionBitsPerAxis { get; }

    /// <summary>
    /// Gets the quantization bit width for each smallest-three quaternion component.
    /// </summary>
    public int RotationBitsPerComponent { get; }

    /// <inheritdoc />
    public string TypeName => "Aibou.Networking.NetTransform3D";

    /// <inheritdoc />
    public int FieldCount => 2;

    /// <inheritdoc />
    public void Quantize(in NetTransform3D source, out NetTransform3D quantized)
    {
        Vector3 pos = new(
            QuantizeAxis(source.Position.X, MinPosition.X, MaxPosition.X, _posInvRangeX, _posStepX, _posMaxInteger),
            QuantizeAxis(source.Position.Y, MinPosition.Y, MaxPosition.Y, _posInvRangeY, _posStepY, _posMaxInteger),
            QuantizeAxis(source.Position.Z, MinPosition.Z, MaxPosition.Z, _posInvRangeZ, _posStepZ, _posMaxInteger));

        Quaternion rot = QuantizeQuaternion(source.Rotation);
        quantized = new NetTransform3D(pos, rot);
    }

    private static float QuantizeAxis(float value, float min, float max, double invRange, double step, double maxInt)
    {
        float clamped = float.IsFinite(value) ? System.Math.Clamp(value, min, max) : min;
        double scaled = System.Math.Round(((double)clamped - min) * invRange);
        if (scaled <= 0.0)
        {
            return min;
        }

        if (scaled >= maxInt)
        {
            return max;
        }

        return (float)(min + scaled * step);
    }

    private Quaternion QuantizeQuaternion(Quaternion value)
    {
        if (value == Quaternion.Identity)
        {
            return _identityQuantized;
        }

        Quaternion q = value;
        float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
        if (!float.IsFinite(lenSq) || lenSq < 1e-12f)
        {
            q = Quaternion.Identity;
        }
        else
        {
            float invLen = 1.0f / MathF.Sqrt(lenSq);
            q = new Quaternion(q.X * invLen, q.Y * invLen, q.Z * invLen, q.W * invLen);
        }

        float ax = MathF.Abs(q.X);
        float ay = MathF.Abs(q.Y);
        float az = MathF.Abs(q.Z);
        float aw = MathF.Abs(q.W);

        int largest = 0;
        float maxAbs = ax;
        if (ay > maxAbs)
        {
            largest = 1;
            maxAbs = ay;
        }
        if (az > maxAbs)
        {
            largest = 2;
            maxAbs = az;
        }
        if (aw > maxAbs)
        {
            largest = 3;
        }

        float sign = largest switch
        {
            0 => q.X < 0f ? -1f : 1f,
            1 => q.Y < 0f ? -1f : 1f,
            2 => q.Z < 0f ? -1f : 1f,
            _ => q.W < 0f ? -1f : 1f,
        };

        float c0, c1, c2;
        switch (largest)
        {
            case 0:
                c0 = q.Y * sign;
                c1 = q.Z * sign;
                c2 = q.W * sign;
                break;
            case 1:
                c0 = q.X * sign;
                c1 = q.Z * sign;
                c2 = q.W * sign;
                break;
            case 2:
                c0 = q.X * sign;
                c1 = q.Y * sign;
                c2 = q.W * sign;
                break;
            default:
                c0 = q.X * sign;
                c1 = q.Y * sign;
                c2 = q.Z * sign;
                break;
        }

        float d0 = QuantizeRotComponent(c0, out ulong q0);
        float d1 = QuantizeRotComponent(c1, out ulong q1);
        float d2 = QuantizeRotComponent(c2, out ulong q2);

        ulong center = 1UL << (RotationBitsPerComponent - 1);
        float dLargest = 0f;
        for (int iter = 0; iter < 4; iter++)
        {
            float sumSq = d0 * d0 + d1 * d1 + d2 * d2;
            dLargest = sumSq < 1.0f ? MathF.Sqrt(1.0f - sumSq) : 0.0f;

            bool nudged = false;
            if (MathF.Abs(d0) >= dLargest)
            {
                q0 = q0 >= center ? q0 - 1 : q0 + 1;
                d0 = (float)(-InvSqrt2 + q0 * _rotStep);
                nudged = true;
            }
            if (MathF.Abs(d1) >= dLargest)
            {
                q1 = q1 >= center ? q1 - 1 : q1 + 1;
                d1 = (float)(-InvSqrt2 + q1 * _rotStep);
                nudged = true;
            }
            if (MathF.Abs(d2) >= dLargest)
            {
                q2 = q2 >= center ? q2 - 1 : q2 + 1;
                d2 = (float)(-InvSqrt2 + q2 * _rotStep);
                nudged = true;
            }
            if (!nudged)
            {
                break;
            }
        }

        Quaternion result = largest switch
        {
            0 => new Quaternion(dLargest, d0, d1, d2),
            1 => new Quaternion(d0, dLargest, d1, d2),
            2 => new Quaternion(d0, d1, dLargest, d2),
            _ => new Quaternion(d0, d1, d2, dLargest),
        };

        float resLenSq = result.X * result.X + result.Y * result.Y + result.Z * result.Z + result.W * result.W;
        if (resLenSq > 1e-12f)
        {
            float invLen = 1.0f / MathF.Sqrt(resLenSq);
            return new Quaternion(result.X * invLen, result.Y * invLen, result.Z * invLen, result.W * invLen);
        }

        return Quaternion.Identity;
    }

    private float QuantizeRotComponent(float value, out ulong code)
    {
        float clamped = float.IsFinite(value) ? System.Math.Clamp(value, -InvSqrt2, InvSqrt2) : -InvSqrt2;
        double scaled = System.Math.Round(((double)clamped + InvSqrt2) * _rotInvRange);
        if (scaled <= 0.0)
        {
            code = 0UL;
            return -InvSqrt2;
        }
        if (scaled >= _rotMaxInteger)
        {
            code = (ulong)_rotMaxInteger;
            return InvSqrt2;
        }
        code = (ulong)scaled;
        return (float)(-InvSqrt2 + code * _rotStep);
    }

    /// <inheritdoc />
    public ulong ComputeChangeMask(in NetTransform3D current, in NetTransform3D baseline)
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

        return mask;
    }

    /// <inheritdoc />
    public void WriteDelta(ref NetBitWriter writer, in NetTransform3D current, in NetTransform3D baseline, ulong changeMask)
    {
        ulong masked = changeMask & (PositionBit | RotationBit);
        writer.WriteBits(masked, 2);

        if ((masked & PositionBit) != 0)
        {
            writer.WriteQuantizedVector3(current.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        }

        if ((masked & RotationBit) != 0)
        {
            writer.WriteSmallestThreeQuaternion(current.Rotation, RotationBitsPerComponent);
        }
    }

    /// <inheritdoc />
    public bool TryReadDelta(ref NetBitReader reader, in NetTransform3D baseline, out NetTransform3D result)
    {
        if (!reader.TryReadBits(2, out ulong mask))
        {
            result = baseline;
            return false;
        }

        Vector3 pos = baseline.Position;
        Quaternion rot = baseline.Rotation;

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

        result = new NetTransform3D(pos, rot);
        return true;
    }
}
