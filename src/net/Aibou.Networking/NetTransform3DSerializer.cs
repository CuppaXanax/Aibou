using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Serializes <see cref="NetTransform3D"/> components using per-axis quantized position and 32-bit smallest-three quaternion compression.
/// </summary>
public sealed class NetTransform3DSerializer : INetComponentSerializer<NetTransform3D>
{
    private const ulong PositionBit = 1UL << 0;
    private const ulong RotationBit = 1UL << 1;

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
        Span<byte> scratch = stackalloc byte[32];
        var writer = new NetBitWriter(scratch);
        writer.WriteQuantizedVector3(source.Position, MinPosition, MaxPosition, PositionBitsPerAxis);
        writer.WriteSmallestThreeQuaternion(source.Rotation, RotationBitsPerComponent);
        int bytes = writer.Flush();

        var reader = new NetBitReader(scratch.Slice(0, bytes));
        Vector3 pos = reader.ReadQuantizedVector3(MinPosition, MaxPosition, PositionBitsPerAxis);
        Quaternion rot = reader.ReadSmallestThreeQuaternion(RotationBitsPerComponent);
        quantized = new NetTransform3D(pos, rot);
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
