using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Networking;

/// <summary>
/// Reads bit-packed network payloads from a <see cref="ReadOnlySpan{T}"/> without managed allocations or throwing exceptions on malformed input.
/// Any out-of-bounds or invalid read sets the sticky <see cref="HasError"/> flag.
/// </summary>
public ref struct NetBitReader
{
    private const float InvSqrt2 = 0.7071067811865475244f;

    private readonly ReadOnlySpan<byte> _buffer;
    private readonly int _totalBits;
    private int _bitPosition;
    private int _byteIndex;
    private ulong _scratch;
    private int _scratchBits;
    private bool _hasError;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetBitReader"/> struct over the specified byte span.
    /// </summary>
    /// <param name="buffer">The source byte span.</param>
    public NetBitReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _totalBits = buffer.Length * 8;
        _bitPosition = 0;
        _byteIndex = 0;
        _scratch = 0;
        _scratchBits = 0;
        _hasError = false;
    }

    /// <summary>
    /// Gets the current bit offset from the start of the buffer.
    /// </summary>
    public readonly int BitPosition => _bitPosition;

    /// <summary>
    /// Gets the total number of bits available in the buffer.
    /// </summary>
    public readonly int TotalBits => _totalBits;

    /// <summary>
    /// Gets the number of unread bits remaining in the buffer.
    /// </summary>
    public readonly int RemainingBits => _totalBits - _bitPosition;

    /// <summary>
    /// Gets a value indicating whether any read failed due to truncation, overflow, or invalid encoding.
    /// </summary>
    public readonly bool HasError => _hasError;

    /// <summary>
    /// Marks the reader as corrupt/errored without throwing an exception.
    /// </summary>
    public void SetError() => _hasError = true;

    /// <summary>
    /// Attempts to read a single boolean bit.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadBool(out bool value)
    {
        if (!TryReadBits(1, out ulong bits))
        {
            value = false;
            return false;
        }

        value = bits != 0;
        return true;
    }

    /// <summary>
    /// Reads a single boolean bit, returning <see langword="false"/> and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ReadBool() => TryReadBool(out bool value) && value;

    /// <summary>
    /// Attempts to read <paramref name="bitCount"/> bits (1..64) in little-endian bit order.
    /// </summary>
    /// <param name="bitCount">The number of bits to read, from 1 to 64 inclusive.</param>
    /// <param name="value">When this method returns, contains the extracted bits if successful; otherwise, 0.</param>
    /// <returns><see langword="true"/> if the bits were read; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadBits(int bitCount, out ulong value)
    {
        if (_hasError || (uint)(bitCount - 1) >= 64u || _bitPosition + bitCount > _totalBits)
        {
            _hasError = true;
            value = 0;
            return false;
        }

        if (bitCount > 56)
        {
            ulong low = ReadBitsInternal(32);
            ulong high = ReadBitsInternal(bitCount - 32);
            value = low | (high << 32);
            return true;
        }

        value = ReadBitsInternal(bitCount);
        return true;
    }

    /// <summary>
    /// Reads <paramref name="bitCount"/> bits (1..64), returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadBits(int bitCount) => TryReadBits(bitCount, out ulong value) ? value : 0UL;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong ReadBitsInternal(int bitCount)
    {
        while (_scratchBits < bitCount)
        {
            _scratch |= (ulong)_buffer[_byteIndex++] << _scratchBits;
            _scratchBits += 8;
        }

        ulong mask = (1UL << bitCount) - 1UL;
        ulong result = _scratch & mask;
        _scratch >>= bitCount;
        _scratchBits -= bitCount;
        _bitPosition += bitCount;
        return result;
    }

    /// <summary>
    /// Attempts to read an 8-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadByte(out byte value)
    {
        if (!TryReadBits(8, out ulong bits))
        {
            value = 0;
            return false;
        }

        value = (byte)bits;
        return true;
    }

    /// <summary>
    /// Reads an 8-bit unsigned integer, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadByte() => TryReadByte(out byte value) ? value : (byte)0;

    /// <summary>
    /// Attempts to read a 16-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadUInt16(out ushort value)
    {
        if (!TryReadBits(16, out ulong bits))
        {
            value = 0;
            return false;
        }

        value = (ushort)bits;
        return true;
    }

    /// <summary>
    /// Reads a 16-bit unsigned integer, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort ReadUInt16() => TryReadUInt16(out ushort value) ? value : (ushort)0;

    /// <summary>
    /// Attempts to read a 32-bit unsigned integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadUInt32(out uint value)
    {
        if (!TryReadBits(32, out ulong bits))
        {
            value = 0;
            return false;
        }

        value = (uint)bits;
        return true;
    }

    /// <summary>
    /// Reads a 32-bit unsigned integer, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadUInt32() => TryReadUInt32(out uint value) ? value : 0u;

    /// <summary>
    /// Attempts to read a 32-bit signed integer.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadInt32(out int value)
    {
        if (!TryReadBits(32, out ulong bits))
        {
            value = 0;
            return false;
        }

        value = (int)(uint)bits;
        return true;
    }

    /// <summary>
    /// Reads a 32-bit signed integer, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadInt32() => TryReadInt32(out int value) ? value : 0;

    /// <summary>
    /// Attempts to read a variable-length unsigned 32-bit integer encoded by <see cref="NetBitWriter.WriteVarUInt"/>.
    /// Rejects overlong (>5 byte) encodings by setting <see cref="HasError"/>.
    /// </summary>
    public bool TryReadVarUInt(out uint value)
    {
        uint result = 0;
        int shift = 0;
        for (int i = 0; i < 5; i++)
        {
            if (!TryReadBits(8, out ulong chunk))
            {
                value = 0;
                return false;
            }

            if (i == 4 && (chunk & 0xF0UL) != 0)
            {
                _hasError = true;
                value = 0;
                return false;
            }

            result |= (uint)(chunk & 0x7FUL) << shift;
            if ((chunk & 0x80UL) == 0)
            {
                value = result;
                return true;
            }

            shift += 7;
        }

        _hasError = true;
        value = 0;
        return false;
    }

    /// <summary>
    /// Reads a variable-length unsigned 32-bit integer, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    public uint ReadVarUInt() => TryReadVarUInt(out uint value) ? value : 0u;

    /// <summary>
    /// Attempts to read a quantized floating-point value within [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    public bool TryReadQuantizedFloat(float min, float max, int bits, out float value)
    {
        if (_hasError || (uint)(bits - 1) >= 32u || max <= min || !float.IsFinite(min) || !float.IsFinite(max))
        {
            _hasError = true;
            value = 0f;
            return false;
        }

        if (!TryReadBits(bits, out ulong encoded))
        {
            value = 0f;
            return false;
        }

        value = NetBitWriter.DequantizeFloat(encoded, min, max, bits);
        return true;
    }

    /// <summary>
    /// Reads a quantized floating-point value, returning 0 and setting <see cref="HasError"/> on failure.
    /// </summary>
    public float ReadQuantizedFloat(float min, float max, int bits) =>
        TryReadQuantizedFloat(min, max, bits, out float value) ? value : 0f;

    /// <summary>
    /// Attempts to read a quantized <see cref="Vector3"/> within [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    public bool TryReadQuantizedVector3(in Vector3 min, in Vector3 max, int bitsPerAxis, out Vector3 value)
    {
        if (!TryReadQuantizedFloat(min.X, max.X, bitsPerAxis, out float x) ||
            !TryReadQuantizedFloat(min.Y, max.Y, bitsPerAxis, out float y) ||
            !TryReadQuantizedFloat(min.Z, max.Z, bitsPerAxis, out float z))
        {
            value = default;
            return false;
        }

        value = new Vector3(x, y, z);
        return true;
    }

    /// <summary>
    /// Reads a quantized <see cref="Vector3"/>, returning <see cref="Vector3.Zero"/> and setting <see cref="HasError"/> on failure.
    /// </summary>
    public Vector3 ReadQuantizedVector3(in Vector3 min, in Vector3 max, int bitsPerAxis) =>
        TryReadQuantizedVector3(min, max, bitsPerAxis, out Vector3 value) ? value : Vector3.Zero;

    /// <summary>
    /// Attempts to decode a unit <see cref="Quaternion"/> encoded by <see cref="NetBitWriter.WriteSmallestThreeQuaternion"/>.
    /// </summary>
    /// <param name="value">When this method returns, contains the reconstructed unit quaternion if successful; otherwise, <see cref="Quaternion.Identity"/>.</param>
    /// <param name="bitsPerComponent">The bit width for each of the three smallest components, from 2 to 20 inclusive. Defaults to 10.</param>
    /// <returns><see langword="true"/> if the quaternion was decoded; otherwise, <see langword="false"/>.</returns>
    public bool TryReadSmallestThreeQuaternion(out Quaternion value, int bitsPerComponent = 10)
    {
        if (_hasError || bitsPerComponent is < 2 or > 20)
        {
            _hasError = true;
            value = Quaternion.Identity;
            return false;
        }

        if (!TryReadBits(2, out ulong largestBits) ||
            !TryReadQuantizedFloat(-InvSqrt2, InvSqrt2, bitsPerComponent, out float c0) ||
            !TryReadQuantizedFloat(-InvSqrt2, InvSqrt2, bitsPerComponent, out float c1) ||
            !TryReadQuantizedFloat(-InvSqrt2, InvSqrt2, bitsPerComponent, out float c2))
        {
            value = Quaternion.Identity;
            return false;
        }

        float sumSq = c0 * c0 + c1 * c1 + c2 * c2;
        float largest = MathF.Sqrt(MathF.Max(0f, 1.0f - sumSq));

        Quaternion q = (int)largestBits switch
        {
            0 => new Quaternion(largest, c0, c1, c2),
            1 => new Quaternion(c0, largest, c1, c2),
            2 => new Quaternion(c0, c1, largest, c2),
            _ => new Quaternion(c0, c1, c2, largest)
        };

        float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
        if (lenSq > 1e-12f)
        {
            float invLen = 1.0f / MathF.Sqrt(lenSq);
            value = new Quaternion(q.X * invLen, q.Y * invLen, q.Z * invLen, q.W * invLen);
        }
        else
        {
            value = Quaternion.Identity;
        }

        return true;
    }

    /// <summary>
    /// Reads a smallest-three encoded unit <see cref="Quaternion"/>, returning <see cref="Quaternion.Identity"/> and setting <see cref="HasError"/> on failure.
    /// </summary>
    public Quaternion ReadSmallestThreeQuaternion(int bitsPerComponent = 10) =>
        TryReadSmallestThreeQuaternion(out Quaternion value, bitsPerComponent) ? value : Quaternion.Identity;
}
