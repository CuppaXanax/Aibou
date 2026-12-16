using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Networking.Lockstep;

/// <summary>
/// Deterministic Q32.32 signed fixed-point number using integer-only arithmetic for bit-exact cross-platform RTS lockstep simulation.
/// </summary>
public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>
{
    /// <summary>The number of fractional bits (32).</summary>
    public const int FractionalBits = 32;

    private const long OneRaw = 1L << FractionalBits;
    private const double ScaleDouble = 4294967296.0;
    private const double InvScaleDouble = 1.0 / ScaleDouble;

    /// <summary>Gets the raw Q32.32 signed 64-bit integer representation.</summary>
    public long RawValue { get; }

    /// <summary>Gets the value <c>0</c>.</summary>
    public static Fix64 Zero => default;

    /// <summary>Gets the value <c>1</c>.</summary>
    public static Fix64 One => new(OneRaw);

    /// <summary>Gets the value <c>0.5</c>.</summary>
    public static Fix64 Half => new(OneRaw >> 1);

    /// <summary>Gets the value <c>-1</c>.</summary>
    public static Fix64 NegativeOne => new(-OneRaw);

    /// <summary>Gets the smallest positive representable value (<c>2^-32</c>).</summary>
    public static Fix64 Epsilon => new(1L);

    /// <summary>Gets the minimum representable <see cref="Fix64"/> value.</summary>
    public static Fix64 MinValue => new(long.MinValue);

    /// <summary>Gets the maximum representable <see cref="Fix64"/> value.</summary>
    public static Fix64 MaxValue => new(long.MaxValue);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Fix64(long rawValue)
    {
        RawValue = rawValue;
    }

    /// <summary>Creates a <see cref="Fix64"/> directly from a raw Q32.32 integer value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromRaw(long rawValue) => new(rawValue);

    /// <summary>Creates a <see cref="Fix64"/> from a 32-bit signed integer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromInt(int value) => new((long)value << FractionalBits);

    /// <summary>Creates a <see cref="Fix64"/> from a single-precision floating-point value (for authoring/setup; avoid in lockstep hot paths).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromFloat(float value) => new((long)System.Math.Round((double)value * ScaleDouble));

    /// <summary>Creates a <see cref="Fix64"/> from a double-precision floating-point value (for authoring/setup; avoid in lockstep hot paths).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 FromDouble(double value) => new((long)System.Math.Round(value * ScaleDouble));

    /// <summary>Converts this fixed-point value to a single-precision <see cref="float"/> for rendering or display.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ToFloat() => (float)(RawValue * InvScaleDouble);

    /// <summary>Converts this fixed-point value to a double-precision <see cref="double"/> for display.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double ToDouble() => RawValue * InvScaleDouble;

    /// <summary>Returns the floor integer part of this value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ToIntFloor() => (int)(RawValue >> FractionalBits);

    /// <summary>Returns the absolute value of <paramref name="value"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Abs(Fix64 value) =>
        value.RawValue == long.MinValue ? MaxValue : new(value.RawValue < 0 ? -value.RawValue : value.RawValue);

    /// <summary>Returns the smaller of two <see cref="Fix64"/> values.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Min(Fix64 a, Fix64 b) => a.RawValue <= b.RawValue ? a : b;

    /// <summary>Returns the larger of two <see cref="Fix64"/> values.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Max(Fix64 a, Fix64 b) => a.RawValue >= b.RawValue ? a : b;

    /// <summary>Clamps <paramref name="value"/> to the inclusive range [<paramref name="min"/>, <paramref name="max"/>].</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Clamp(Fix64 value, Fix64 min, Fix64 max)
    {
        if (value.RawValue < min.RawValue)
        {
            return min;
        }

        if (value.RawValue > max.RawValue)
        {
            return max;
        }

        return value;
    }

    /// <summary>
    /// Computes the deterministic integer square root of <paramref name="value"/> using 128-bit integer arithmetic.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is negative.</exception>
    public static Fix64 Sqrt(Fix64 value)
    {
        if (value.RawValue < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Cannot compute Fix64.Sqrt of a negative value.");
        }

        if (value.RawValue == 0)
        {
            return Zero;
        }

        // Solve floor(sqrt(RawValue * 2^32)) in exact 128-bit unsigned integer arithmetic.
        UInt128 n = ((UInt128)(ulong)value.RawValue) << FractionalBits;
        int bitLength = 128 - (int)UInt128.LeadingZeroCount(n);
        UInt128 x = UInt128.One << ((bitLength + 1) >> 1);

        while (true)
        {
            UInt128 next = (x + (n / x)) >> 1;
            if (next >= x)
            {
                break;
            }

            x = next;
        }

        return new((long)(ulong)x);
    }

    /// <summary>Adds two <see cref="Fix64"/> values.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Add(Fix64 left, Fix64 right) => new(unchecked(left.RawValue + right.RawValue));

    /// <summary>Subtracts <paramref name="right"/> from <paramref name="left"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Subtract(Fix64 left, Fix64 right) => new(unchecked(left.RawValue - right.RawValue));

    /// <summary>Negates <paramref name="value"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Negate(Fix64 value) => new(unchecked(-value.RawValue));

    /// <summary>Multiplies two <see cref="Fix64"/> values using exact 128-bit intermediate arithmetic.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Multiply(Fix64 left, Fix64 right)
    {
        Int128 product = (Int128)left.RawValue * right.RawValue;
        return new((long)(product >> FractionalBits));
    }

    /// <summary>Divides <paramref name="left"/> by <paramref name="right"/> using exact 128-bit intermediate arithmetic.</summary>
    /// <exception cref="DivideByZeroException"><paramref name="right"/> is zero.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Divide(Fix64 left, Fix64 right)
    {
        if (right.RawValue == 0)
        {
            throw new DivideByZeroException("Attempted to divide Fix64 by zero.");
        }

        Int128 dividend = ((Int128)left.RawValue) << FractionalBits;
        return new((long)(dividend / right.RawValue));
    }

    /// <summary>Adds two <see cref="Fix64"/> values.</summary>
    public static Fix64 operator +(Fix64 left, Fix64 right) => Add(left, right);

    /// <summary>Subtracts two <see cref="Fix64"/> values.</summary>
    public static Fix64 operator -(Fix64 left, Fix64 right) => Subtract(left, right);

    /// <summary>Negates a <see cref="Fix64"/> value.</summary>
    public static Fix64 operator -(Fix64 value) => Negate(value);

    /// <summary>Multiplies two <see cref="Fix64"/> values.</summary>
    public static Fix64 operator *(Fix64 left, Fix64 right) => Multiply(left, right);

    /// <summary>Divides two <see cref="Fix64"/> values.</summary>
    public static Fix64 operator /(Fix64 left, Fix64 right) => Divide(left, right);

    /// <summary>Determines whether two <see cref="Fix64"/> values are equal.</summary>
    public static bool operator ==(Fix64 left, Fix64 right) => left.RawValue == right.RawValue;

    /// <summary>Determines whether two <see cref="Fix64"/> values are not equal.</summary>
    public static bool operator !=(Fix64 left, Fix64 right) => left.RawValue != right.RawValue;

    /// <summary>Determines whether <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(Fix64 left, Fix64 right) => left.RawValue < right.RawValue;

    /// <summary>Determines whether <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(Fix64 left, Fix64 right) => left.RawValue <= right.RawValue;

    /// <summary>Determines whether <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(Fix64 left, Fix64 right) => left.RawValue > right.RawValue;

    /// <summary>Determines whether <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(Fix64 left, Fix64 right) => left.RawValue >= right.RawValue;

    /// <inheritdoc />
    public bool Equals(Fix64 other) => RawValue == other.RawValue;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Fix64 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => RawValue.GetHashCode();

    /// <inheritdoc />
    public int CompareTo(Fix64 other) => RawValue.CompareTo(other.RawValue);

    /// <inheritdoc />
    public override string ToString() => ToDouble().ToString("G9", CultureInfo.InvariantCulture);
}
