using System.Globalization;
using System.Runtime.CompilerServices;

namespace Aibou.Networking.Lockstep;

/// <summary>
/// Deterministic 3D vector backed by <see cref="Fix64"/> components for bit-exact RTS lockstep simulation.
/// </summary>
public struct FixVector3 : IEquatable<FixVector3>
{
    /// <summary>The X component.</summary>
    public Fix64 X;

    /// <summary>The Y component.</summary>
    public Fix64 Y;

    /// <summary>The Z component.</summary>
    public Fix64 Z;

    /// <summary>Gets the zero vector <c>(0, 0, 0)</c>.</summary>
    public static FixVector3 Zero => default;

    /// <summary>Gets the unit X vector <c>(1, 0, 0)</c>.</summary>
    public static FixVector3 UnitX => new(Fix64.One, Fix64.Zero, Fix64.Zero);

    /// <summary>Gets the unit Y vector <c>(0, 1, 0)</c>.</summary>
    public static FixVector3 UnitY => new(Fix64.Zero, Fix64.One, Fix64.Zero);

    /// <summary>Gets the unit Z vector <c>(0, 0, 1)</c>.</summary>
    public static FixVector3 UnitZ => new(Fix64.Zero, Fix64.Zero, Fix64.One);

    /// <summary>Initializes a new instance of the <see cref="FixVector3"/> struct.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FixVector3(Fix64 x, Fix64 y, Fix64 z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>Computes the dot product of <paramref name="a"/> and <paramref name="b"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fix64 Dot(FixVector3 a, FixVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    /// <summary>Computes the cross product of <paramref name="a"/> and <paramref name="b"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FixVector3 Cross(FixVector3 a, FixVector3 b) =>
        new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

    /// <summary>Returns the squared length of this vector.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Fix64 LengthSquared() => X * X + Y * Y + Z * Z;

    /// <summary>Returns the deterministic Euclidean length of this vector without intermediate overflow.</summary>
    public readonly Fix64 Length()
    {
        Fix64 maxComp = Fix64.Max(Fix64.Max(Fix64.Abs(X), Fix64.Abs(Y)), Fix64.Abs(Z));
        if (maxComp == Fix64.Zero)
        {
            return Fix64.Zero;
        }

        // Fast exact path when LengthSquared cannot overflow Q32.32 (maxComp <= 20,000 => 3*maxComp^2 <= 1.2e9 < 2^31).
        if (maxComp <= Fix64.FromInt(20000))
        {
            return Fix64.Sqrt(X * X + Y * Y + Z * Z);
        }

        Fix64 sx = X / maxComp;
        Fix64 sy = Y / maxComp;
        Fix64 sz = Z / maxComp;
        return maxComp * Fix64.Sqrt(sx * sx + sy * sy + sz * sz);
    }

    /// <summary>Returns a unit-length copy of <paramref name="value"/>, or <see cref="Zero"/> if its length is zero, without intermediate overflow.</summary>
    public static FixVector3 Normalize(FixVector3 value)
    {
        Fix64 maxComp = Fix64.Max(Fix64.Max(Fix64.Abs(value.X), Fix64.Abs(value.Y)), Fix64.Abs(value.Z));
        if (maxComp == Fix64.Zero)
        {
            return Zero;
        }

        if (maxComp <= Fix64.FromInt(20000))
        {
            Fix64 len = Fix64.Sqrt(value.X * value.X + value.Y * value.Y + value.Z * value.Z);
            return len == Fix64.Zero ? Zero : new(value.X / len, value.Y / len, value.Z / len);
        }

        Fix64 sx = value.X / maxComp;
        Fix64 sy = value.Y / maxComp;
        Fix64 sz = value.Z / maxComp;
        Fix64 scaledLen = Fix64.Sqrt(sx * sx + sy * sy + sz * sz);
        return scaledLen == Fix64.Zero ? Zero : new(sx / scaledLen, sy / scaledLen, sz / scaledLen);
    }

    /// <summary>Adds two vectors.</summary>
    public static FixVector3 Add(FixVector3 left, FixVector3 right) => new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    /// <summary>Subtracts <paramref name="right"/> from <paramref name="left"/>.</summary>
    public static FixVector3 Subtract(FixVector3 left, FixVector3 right) => new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    /// <summary>Negates a vector.</summary>
    public static FixVector3 Negate(FixVector3 value) => new(-value.X, -value.Y, -value.Z);

    /// <summary>Multiplies a vector by a scalar.</summary>
    public static FixVector3 Multiply(FixVector3 value, Fix64 scalar) => new(value.X * scalar, value.Y * scalar, value.Z * scalar);

    /// <summary>Divides a vector by a scalar.</summary>
    public static FixVector3 Divide(FixVector3 value, Fix64 scalar) => new(value.X / scalar, value.Y / scalar, value.Z / scalar);

    /// <summary>Adds two vectors.</summary>
    public static FixVector3 operator +(FixVector3 left, FixVector3 right) => Add(left, right);

    /// <summary>Subtracts two vectors.</summary>
    public static FixVector3 operator -(FixVector3 left, FixVector3 right) => Subtract(left, right);

    /// <summary>Negates a vector.</summary>
    public static FixVector3 operator -(FixVector3 value) => Negate(value);

    /// <summary>Scales a vector by a scalar.</summary>
    public static FixVector3 operator *(FixVector3 value, Fix64 scalar) => Multiply(value, scalar);

    /// <summary>Scales a vector by a scalar.</summary>
    public static FixVector3 operator *(Fix64 scalar, FixVector3 value) => Multiply(value, scalar);

    /// <summary>Divides a vector by a scalar.</summary>
    public static FixVector3 operator /(FixVector3 value, Fix64 scalar) => Divide(value, scalar);

    /// <summary>Determines whether two vectors are equal.</summary>
    public static bool operator ==(FixVector3 left, FixVector3 right) => left.Equals(right);

    /// <summary>Determines whether two vectors are not equal.</summary>
    public static bool operator !=(FixVector3 left, FixVector3 right) => !left.Equals(right);

    /// <inheritdoc />
    public readonly bool Equals(FixVector3 other) => X == other.X && Y == other.Y && Z == other.Z;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is FixVector3 other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z);

    /// <inheritdoc />
    public override readonly string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X}, {Y}, {Z})");
}
