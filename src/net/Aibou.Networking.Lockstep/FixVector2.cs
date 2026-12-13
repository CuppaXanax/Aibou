using System.Globalization;
using System.Runtime.CompilerServices;

namespace Aibou.Networking.Lockstep;

/// <summary>
/// Deterministic 2D vector backed by <see cref="Fix64"/> components for bit-exact RTS lockstep simulation.
/// </summary>
public struct FixVector2 : IEquatable<FixVector2>
{
    /// <summary>The X component.</summary>
    public Fix64 X;

    /// <summary>The Y component.</summary>
    public Fix64 Y;

    /// <summary>Gets the zero vector <c>(0, 0)</c>.</summary>
    public static FixVector2 Zero => default;

    /// <summary>Gets the unit X vector <c>(1, 0)</c>.</summary>
    public static FixVector2 UnitX => new(Fix64.One, Fix64.Zero);

    /// <summary>Gets the unit Y vector <c>(0, 1)</c>.</summary>
    public static FixVector2 UnitY => new(Fix64.Zero, Fix64.One);

    /// <summary>Initializes a new instance of the <see cref="FixVector2"/> struct.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FixVector2(Fix64 x, Fix64 y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Computes the dot product of <paramref name="a"/> and <paramref name="b"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Dot(FixVector2 a, FixVector2 b) => a.X * b.X + a.Y * b.Y;

    /// <summary>Returns the squared length of this vector.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Fix64 LengthSquared() => X * X + Y * Y;

    /// <summary>Returns the deterministic Euclidean length of this vector without intermediate overflow.</summary>
    public readonly Fix64 Length()
    {
        Fix64 maxComp = Fix64.Max(Fix64.Abs(X), Fix64.Abs(Y));
        if (maxComp == Fix64.Zero)
        {
            return Fix64.Zero;
        }

        // Fast exact path when LengthSquared cannot overflow Q32.32 (maxComp <= 30,000 => 2*maxComp^2 <= 1.8e9 < 2^31).
        if (maxComp <= Fix64.FromInt(30000))
        {
            return Fix64.Sqrt(X * X + Y * Y);
        }

        Fix64 sx = X / maxComp;
        Fix64 sy = Y / maxComp;
        return maxComp * Fix64.Sqrt(sx * sx + sy * sy);
    }

    /// <summary>Returns a unit-length copy of <paramref name="value"/>, or <see cref="Zero"/> if its length is zero, without intermediate overflow.</summary>
    public static FixVector2 Normalize(FixVector2 value)
    {
        Fix64 maxComp = Fix64.Max(Fix64.Abs(value.X), Fix64.Abs(value.Y));
        if (maxComp == Fix64.Zero)
        {
            return Zero;
        }

        if (maxComp <= Fix64.FromInt(30000))
        {
            Fix64 len = Fix64.Sqrt(value.X * value.X + value.Y * value.Y);
            return len == Fix64.Zero ? Zero : new(value.X / len, value.Y / len);
        }

        Fix64 sx = value.X / maxComp;
        Fix64 sy = value.Y / maxComp;
        Fix64 scaledLen = Fix64.Sqrt(sx * sx + sy * sy);
        return scaledLen == Fix64.Zero ? Zero : new(sx / scaledLen, sy / scaledLen);
    }

    /// <summary>Adds two vectors.</summary>
    public static FixVector2 Add(FixVector2 left, FixVector2 right) => new(left.X + right.X, left.Y + right.Y);

    /// <summary>Subtracts <paramref name="right"/> from <paramref name="left"/>.</summary>
    public static FixVector2 Subtract(FixVector2 left, FixVector2 right) => new(left.X - right.X, left.Y - right.Y);

    /// <summary>Negates a vector.</summary>
    public static FixVector2 Negate(FixVector2 value) => new(-value.X, -value.Y);

    /// <summary>Multiplies a vector by a scalar.</summary>
    public static FixVector2 Multiply(FixVector2 value, Fix64 scalar) => new(value.X * scalar, value.Y * scalar);

    /// <summary>Divides a vector by a scalar.</summary>
    public static FixVector2 Divide(FixVector2 value, Fix64 scalar) => new(value.X / scalar, value.Y / scalar);

    /// <summary>Adds two vectors.</summary>
    public static FixVector2 operator +(FixVector2 left, FixVector2 right) => Add(left, right);

    /// <summary>Subtracts two vectors.</summary>
    public static FixVector2 operator -(FixVector2 left, FixVector2 right) => Subtract(left, right);

    /// <summary>Negates a vector.</summary>
    public static FixVector2 operator -(FixVector2 value) => Negate(value);

    /// <summary>Scales a vector by a scalar.</summary>
    public static FixVector2 operator *(FixVector2 value, Fix64 scalar) => Multiply(value, scalar);

    /// <summary>Scales a vector by a scalar.</summary>
    public static FixVector2 operator *(Fix64 scalar, FixVector2 value) => Multiply(value, scalar);

    /// <summary>Divides a vector by a scalar.</summary>
    public static FixVector2 operator /(FixVector2 value, Fix64 scalar) => Divide(value, scalar);

    /// <summary>Determines whether two vectors are equal.</summary>
    public static bool operator ==(FixVector2 left, FixVector2 right) => left.Equals(right);

    /// <summary>Determines whether two vectors are not equal.</summary>
    public static bool operator !=(FixVector2 left, FixVector2 right) => !left.Equals(right);

    /// <inheritdoc />
    public readonly bool Equals(FixVector2 other) => X == other.X && Y == other.Y;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is FixVector2 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y);

    /// <inheritdoc />
    public override readonly string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X}, {Y})");
}
