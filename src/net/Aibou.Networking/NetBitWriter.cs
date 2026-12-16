using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Networking;

/// <summary>
/// Writes bit-packed network payloads into a caller-supplied <see cref="Span{T}"/> without managed allocations or hot-path exceptions.
/// </summary>
public ref struct NetBitWriter
{
    private const float InvSqrt2 = 0.7071067811865475244f;

    private readonly Span<byte> _buffer;
    private readonly int _capacityBits;
    private int _bitPosition;
    private int _byteIndex;
    private ulong _scratch;
    private int _scratchBits;
    private bool _overflowed;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetBitWriter"/> struct targeting the specified byte span.
    /// </summary>
    /// <param name="buffer">The destination byte span.</param>
    public NetBitWriter(Span<byte> buffer)
    {
        _buffer = buffer;
        _capacityBits = buffer.Length * 8;
        _bitPosition = 0;
        _byteIndex = 0;
        _scratch = 0;
        _scratchBits = 0;
        _overflowed = false;
    }

    /// <summary>
    /// Gets the number of bits written so far.
    /// </summary>
    public readonly int BitPosition => _bitPosition;

    /// <summary>
    /// Gets the total capacity of the underlying buffer in bits.
    /// </summary>
    public readonly int CapacityBits => _capacityBits;

    /// <summary>
    /// Gets the number of unwritten bits remaining in the underlying buffer.
    /// </summary>
    public readonly int RemainingBits => _capacityBits - _bitPosition;

    /// <summary>
    /// Gets the number of bytes required to hold all bits written so far.
    /// </summary>
    public readonly int ByteLength => (_bitPosition + 7) >> 3;

    /// <summary>
    /// Gets a value indicating whether any write exceeded buffer capacity or received an invalid bit width.
    /// </summary>
    public readonly bool Overflowed => _overflowed;

    /// <summary>
    /// Gets a value indicating whether the writer is in an error state. Alias for <see cref="Overflowed"/>.
    /// </summary>
    public readonly bool HasError => _overflowed;

    /// <summary>
    /// Captures the current write position and scratch register so a speculative write can be rolled back via <see cref="Rewind"/>.
    /// </summary>
    /// <returns>A <see cref="NetBitWriterMark"/> representing the current writer state.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly NetBitWriterMark Mark() =>
        new(_bitPosition, _byteIndex, _scratch, _scratchBits, _overflowed);

    /// <summary>
    /// Restores the writer to a previously captured <see cref="NetBitWriterMark"/>.
    /// </summary>
    /// <param name="mark">The mark previously returned by <see cref="Mark"/>.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Rewind(NetBitWriterMark mark)
    {
        _bitPosition = mark.BitPosition;
        _byteIndex = mark.ByteIndex;
        _scratch = mark.Scratch;
        _scratchBits = mark.ScratchBits;
        _overflowed = mark.Overflowed;
    }

    /// <summary>
    /// Writes a single boolean bit.
    /// </summary>
    /// <param name="value">The boolean value to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteBool(bool value) => WriteBits(value ? 1UL : 0UL, 1);

    /// <summary>
    /// Writes the lowest <paramref name="bitCount"/> bits of <paramref name="value"/> in little-endian bit order.
    /// </summary>
    /// <param name="value">The unsigned integer containing the bits to write.</param>
    /// <param name="bitCount">The number of bits to write, from 1 to 64 inclusive.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteBits(ulong value, int bitCount)
    {
        if (_overflowed || (uint)(bitCount - 1) >= 64u || _bitPosition + bitCount > _capacityBits)
        {
            _overflowed = true;
            return;
        }

        if (bitCount > 56)
        {
            WriteBitsInternal(value & 0xFFFF_FFFFUL, 32);
            WriteBitsInternal(value >> 32, bitCount - 32);
            return;
        }

        WriteBitsInternal(value, bitCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteBitsInternal(ulong value, int bitCount)
    {
        ulong mask = (1UL << bitCount) - 1UL;
        _scratch |= (value & mask) << _scratchBits;
        _scratchBits += bitCount;
        _bitPosition += bitCount;

        while (_scratchBits >= 8)
        {
            _buffer[_byteIndex++] = (byte)_scratch;
            _scratch >>= 8;
            _scratchBits -= 8;
        }
    }

    /// <summary>
    /// Writes an 8-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteByte(byte value) => WriteBits(value, 8);

    /// <summary>
    /// Writes a 16-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt16(ushort value) => WriteBits(value, 16);

    /// <summary>
    /// Writes a 32-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt32(uint value) => WriteBits(value, 32);

    /// <summary>
    /// Writes a 32-bit signed integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt32(int value) => WriteBits((uint)value, 32);

    /// <summary>
    /// Writes a variable-length unsigned 32-bit integer using 7-bit data chunks with 1 continuation bit per chunk.
    /// </summary>
    /// <param name="value">The value to encode.</param>
    public void WriteVarUInt(uint value)
    {
        while (value >= 0x80u)
        {
            WriteBits((value & 0x7Fu) | 0x80u, 8);
            value >>= 7;
        }

        WriteBits(value, 8);
    }

    /// <summary>
    /// Quantizes a floating-point value within [<paramref name="min"/>, <paramref name="max"/>] into <paramref name="bits"/> bits with error at most half an LSB.
    /// </summary>
    /// <param name="value">The floating-point value to quantize.</param>
    /// <param name="min">The inclusive minimum representable value.</param>
    /// <param name="max">The inclusive maximum representable value.</param>
    /// <param name="bits">The bit width, from 1 to 32 inclusive.</param>
    public void WriteQuantizedFloat(float value, float min, float max, int bits)
    {
        if (_overflowed || (uint)(bits - 1) >= 32u || max <= min || !float.IsFinite(min) || !float.IsFinite(max))
        {
            _overflowed = true;
            return;
        }

        ulong encoded = QuantizeFloat(value, min, max, bits);
        WriteBits(encoded, bits);
    }

    /// <summary>
    /// Quantizes each component of a <see cref="Vector3"/> within [<paramref name="min"/>, <paramref name="max"/>] into <paramref name="bitsPerAxis"/> bits.
    /// </summary>
    /// <param name="value">The vector to quantize.</param>
    /// <param name="min">The per-axis inclusive minimum bounds.</param>
    /// <param name="max">The per-axis inclusive maximum bounds.</param>
    /// <param name="bitsPerAxis">The bit width per axis, from 1 to 32 inclusive.</param>
    public void WriteQuantizedVector3(in Vector3 value, in Vector3 min, in Vector3 max, int bitsPerAxis)
    {
        WriteQuantizedFloat(value.X, min.X, max.X, bitsPerAxis);
        WriteQuantizedFloat(value.Y, min.Y, max.Y, bitsPerAxis);
        WriteQuantizedFloat(value.Z, min.Z, max.Z, bitsPerAxis);
    }

    /// <summary>
    /// Encodes a unit <see cref="Quaternion"/> using smallest-three compression (2-bit largest-component index plus three quantized signed components).
    /// With the default <paramref name="bitsPerComponent"/> of 10, the encoded size is exactly 32 bits.
    /// </summary>
    /// <param name="value">The quaternion to encode.</param>
    /// <param name="bitsPerComponent">The bit width for each of the three smallest components, from 2 to 20 inclusive. Defaults to 10.</param>
    public void WriteSmallestThreeQuaternion(in Quaternion value, int bitsPerComponent = 10)
    {
        if (_overflowed || bitsPerComponent is < 2 or > 20)
        {
            _overflowed = true;
            return;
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
            _ => q.W < 0f ? -1f : 1f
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

        ulong q0 = QuantizeFloat(c0, -InvSqrt2, InvSqrt2, bitsPerComponent);
        ulong q1 = QuantizeFloat(c1, -InvSqrt2, InvSqrt2, bitsPerComponent);
        ulong q2 = QuantizeFloat(c2, -InvSqrt2, InvSqrt2, bitsPerComponent);

        // Guarantee strict idempotency: ensure the reconstructed largest component remains strictly greater
        // than every quantized non-largest component so re-encoding never flips the largest-component index.
        ulong center = 1UL << (bitsPerComponent - 1);
        for (int iter = 0; iter < 4; iter++)
        {
            float d0 = DequantizeFloat(q0, -InvSqrt2, InvSqrt2, bitsPerComponent);
            float d1 = DequantizeFloat(q1, -InvSqrt2, InvSqrt2, bitsPerComponent);
            float d2 = DequantizeFloat(q2, -InvSqrt2, InvSqrt2, bitsPerComponent);
            float sumSq = d0 * d0 + d1 * d1 + d2 * d2;
            float dLargest = sumSq < 1.0f ? MathF.Sqrt(1.0f - sumSq) : 0.0f;

            bool nudged = false;
            if (MathF.Abs(d0) >= dLargest)
            {
                q0 = q0 >= center ? q0 - 1 : q0 + 1;
                nudged = true;
            }
            if (MathF.Abs(d1) >= dLargest)
            {
                q1 = q1 >= center ? q1 - 1 : q1 + 1;
                nudged = true;
            }
            if (MathF.Abs(d2) >= dLargest)
            {
                q2 = q2 >= center ? q2 - 1 : q2 + 1;
                nudged = true;
            }

            if (!nudged)
            {
                break;
            }
        }

        WriteBits((ulong)largest, 2);
        WriteBits(q0, bitsPerComponent);
        WriteBits(q1, bitsPerComponent);
        WriteBits(q2, bitsPerComponent);
    }

    /// <summary>
    /// Flushes any remaining partial byte in the scratch register to the destination buffer and returns the total number of bytes written.
    /// </summary>
    /// <returns>The total number of bytes written to the buffer.</returns>
    public int Flush()
    {
        if (_scratchBits > 0 && _byteIndex < _buffer.Length)
        {
            _buffer[_byteIndex++] = (byte)_scratch;
            _scratch = 0;
            _scratchBits = 0;
        }

        return _byteIndex;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong QuantizeFloat(float value, float min, float max, int bits)
    {
        float clamped = float.IsFinite(value) ? System.Math.Clamp(value, min, max) : min;
        double maxInteger = bits == 32 ? uint.MaxValue : (double)((1UL << bits) - 1UL);
        double normalized = (clamped - (double)min) / ((double)max - (double)min);
        double scaled = System.Math.Round(normalized * maxInteger);
        if (scaled <= 0.0)
        {
            return 0UL;
        }

        if (scaled >= maxInteger)
        {
            return (ulong)maxInteger;
        }

        return (ulong)scaled;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float DequantizeFloat(ulong quantized, float min, float max, int bits)
    {
        double maxInteger = bits == 32 ? uint.MaxValue : (double)((1UL << bits) - 1UL);
        double normalized = quantized / maxInteger;
        return (float)(min + normalized * ((double)max - (double)min));
    }
}
