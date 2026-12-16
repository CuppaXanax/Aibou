using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable two-component 32-bit unsigned integer vector that maps to HLSL <c>uint2</c> and WGSL <c>vec2&lt;u32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="UInt2"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
/// can be used both in ordinary CPU code and inside methods of classes marked with <see cref="AibouShaderAttribute"/>, where the
/// Aibou shader generator translates them to the corresponding HLSL and WGSL vector types.
/// </para>
/// <para>
/// Swizzle properties such as <c>xy</c> and <c>zyx</c> mirror HLSL swizzles. Swizzles with distinct components are writable.
/// Comparison operators are intentionally not provided because HLSL and WGSL produce component-wise Boolean vectors; use
/// <see cref="ShaderMath.Step(float, float)"/> or <see cref="ShaderMath.Select{T}(bool, T, T)"/> instead.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct UInt2 : IEquatable<UInt2>
{
    /// <summary>
    /// The first (<c>x</c>) component of the vector.
    /// </summary>
    public uint x;

    /// <summary>
    /// The second (<c>y</c>) component of the vector.
    /// </summary>
    public uint y;

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt2"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    public UInt2(uint x, uint y)
    {
        this.x = x;
        this.y = y;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt2"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public UInt2(uint value)
    {
        x = value;
        y = value;
    }

    /// <summary>
    /// Gets or sets the component at the specified index.
    /// </summary>
    /// <param name="index">The zero-based component index, from 0 to 1.</param>
    /// <returns>The value of the component at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is less than 0 or greater than 1.</exception>
    public uint this[int index]
    {
        readonly get => index switch
        {
            0 => x,
            1 => y,
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
        set
        {
            switch (index)
            {
                case 0:
                    x = value;
                    break;
                case 1:
                    y = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    /// <summary>
    /// Gets the <c>xx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt2 xx => new(x, x);

    /// <summary>
    /// Gets or sets the <c>xy</c> swizzle of this vector.
    /// </summary>
    public UInt2 xy
    {
        readonly get => new(x, y);
        set
        {
            x = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>yx</c> swizzle of this vector.
    /// </summary>
    public UInt2 yx
    {
        readonly get => new(y, x);
        set
        {
            y = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>yy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt2 yy => new(y, y);

    /// <summary>
    /// Gets the <c>xxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxx => new(x, x, x);

    /// <summary>
    /// Gets the <c>xxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxy => new(x, x, y);

    /// <summary>
    /// Gets the <c>xyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xyx => new(x, y, x);

    /// <summary>
    /// Gets the <c>xyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xyy => new(x, y, y);

    /// <summary>
    /// Gets the <c>yxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yxx => new(y, x, x);

    /// <summary>
    /// Gets the <c>yxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yxy => new(y, x, y);

    /// <summary>
    /// Gets the <c>yyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yyx => new(y, y, x);

    /// <summary>
    /// Gets the <c>yyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yyy => new(y, y, y);

    /// <summary>
    /// Gets the <c>xxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxx => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>xxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxy => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>xxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyx => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>xxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyy => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>xyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxx => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>xyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxy => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>xyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyx => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>xyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyy => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>yxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxx => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>yxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxy => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>yxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyx => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>yxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyy => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>yyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxx => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>yyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxy => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>yyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyx => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>yyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyy => new(y, y, y, y);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator +(UInt2 left, UInt2 right) => new((uint)(left.x + right.x), (uint)(left.y + right.y));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator +(UInt2 left, uint right) => new((uint)(left.x + right), (uint)(left.y + right));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator +(uint left, UInt2 right) => new((uint)(left + right.x), (uint)(left + right.y));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator -(UInt2 left, UInt2 right) => new((uint)(left.x - right.x), (uint)(left.y - right.y));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator -(UInt2 left, uint right) => new((uint)(left.x - right), (uint)(left.y - right));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator -(uint left, UInt2 right) => new((uint)(left - right.x), (uint)(left - right.y));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator *(UInt2 left, UInt2 right) => new((uint)(left.x * right.x), (uint)(left.y * right.y));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator *(UInt2 left, uint right) => new((uint)(left.x * right), (uint)(left.y * right));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator *(uint left, UInt2 right) => new((uint)(left * right.x), (uint)(left * right.y));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator /(UInt2 left, UInt2 right) => new((uint)(left.x / right.x), (uint)(left.y / right.y));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator /(UInt2 left, uint right) => new((uint)(left.x / right), (uint)(left.y / right));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator /(uint left, UInt2 right) => new((uint)(left / right.x), (uint)(left / right.y));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator %(UInt2 left, UInt2 right) => new((uint)(left.x % right.x), (uint)(left.y % right.y));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator %(UInt2 left, uint right) => new((uint)(left.x % right), (uint)(left.y % right));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator %(uint left, UInt2 right) => new((uint)(left % right.x), (uint)(left % right.y));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator &(UInt2 left, UInt2 right) => new((uint)(left.x & right.x), (uint)(left.y & right.y));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator &(UInt2 left, uint right) => new((uint)(left.x & right), (uint)(left.y & right));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator &(uint left, UInt2 right) => new((uint)(left & right.x), (uint)(left & right.y));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator |(UInt2 left, UInt2 right) => new((uint)(left.x | right.x), (uint)(left.y | right.y));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator |(UInt2 left, uint right) => new((uint)(left.x | right), (uint)(left.y | right));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator |(uint left, UInt2 right) => new((uint)(left | right.x), (uint)(left | right.y));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator ^(UInt2 left, UInt2 right) => new((uint)(left.x ^ right.x), (uint)(left.y ^ right.y));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator ^(UInt2 left, uint right) => new((uint)(left.x ^ right), (uint)(left.y ^ right));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt2 operator ^(uint left, UInt2 right) => new((uint)(left ^ right.x), (uint)(left ^ right.y));

    /// <summary>
    /// Computes the component-wise bitwise complement of a vector.
    /// </summary>
    /// <param name="value">The vector to complement.</param>
    /// <returns>The component-wise bitwise complement of <paramref name="value"/>.</returns>
    public static UInt2 operator ~(UInt2 value) => new(~value.x, ~value.y);

    /// <summary>
    /// Shifts every component left by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt2 operator <<(UInt2 value, int shift) => new((uint)(value.x << shift), (uint)(value.y << shift));

    /// <summary>
    /// Shifts every component right by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt2 operator >>(UInt2 value, int shift) => new((uint)(value.x >> shift), (uint)(value.y >> shift));

    /// <summary>
    /// Converts a scalar to a <see cref="UInt2"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator UInt2(uint value) => new(value);

    /// <summary>
    /// Converts a <see cref="Float2"/> to a <see cref="UInt2"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt2(Float2 value) => new((uint)value.x, (uint)value.y);

    /// <summary>
    /// Converts a <see cref="Int2"/> to a <see cref="UInt2"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt2(Int2 value) => new((uint)value.x, (uint)value.y);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="UInt2"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(UInt2 other) => x.Equals(other.x) && y.Equals(other.y);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="UInt2"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is UInt2 other && Equals(other);

    /// <summary>
    /// Returns the hash code for this vector.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override readonly int GetHashCode() => HashCode.Combine(x, y);

    /// <summary>
    /// Returns a string that represents this vector.
    /// </summary>
    /// <returns>A string of the form <c>(x, y, ...)</c> formatted with the invariant culture.</returns>
    public override readonly string ToString() => string.Create(CultureInfo.InvariantCulture, $"({x}, {y})");
}
