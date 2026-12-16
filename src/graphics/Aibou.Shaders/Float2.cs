using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable two-component single-precision floating-point vector that maps to HLSL <c>float2</c> and WGSL <c>vec2&lt;f32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Float2"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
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
public struct Float2 : IEquatable<Float2>
{
    /// <summary>
    /// The first (<c>x</c>) component of the vector.
    /// </summary>
    public float x;

    /// <summary>
    /// The second (<c>y</c>) component of the vector.
    /// </summary>
    public float y;

    /// <summary>
    /// Initializes a new instance of the <see cref="Float2"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    public Float2(float x, float y)
    {
        this.x = x;
        this.y = y;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float2"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public Float2(float value)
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
    public float this[int index]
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
    /// Gets or sets the <c>r</c> color component, which aliases <see cref="x"/>.
    /// </summary>
    public float r
    {
        readonly get => x;
        set => x = value;
    }

    /// <summary>
    /// Gets or sets the <c>g</c> color component, which aliases <see cref="y"/>.
    /// </summary>
    public float g
    {
        readonly get => y;
        set => y = value;
    }

    /// <summary>
    /// Gets the <c>xx</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 xx => new(x, x);

    /// <summary>
    /// Gets or sets the <c>xy</c> swizzle of this vector.
    /// </summary>
    public Float2 xy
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
    public Float2 yx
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
    public readonly Float2 yy => new(y, y);

    /// <summary>
    /// Gets the <c>xxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxx => new(x, x, x);

    /// <summary>
    /// Gets the <c>xxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxy => new(x, x, y);

    /// <summary>
    /// Gets the <c>xyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xyx => new(x, y, x);

    /// <summary>
    /// Gets the <c>xyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xyy => new(x, y, y);

    /// <summary>
    /// Gets the <c>yxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yxx => new(y, x, x);

    /// <summary>
    /// Gets the <c>yxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yxy => new(y, x, y);

    /// <summary>
    /// Gets the <c>yyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyx => new(y, y, x);

    /// <summary>
    /// Gets the <c>yyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyy => new(y, y, y);

    /// <summary>
    /// Gets the <c>xxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxx => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>xxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxy => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>xxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyx => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>xxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyy => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>xyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxx => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>xyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxy => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>xyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyx => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>xyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyy => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>yxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxx => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>yxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxy => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>yxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyx => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>yxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyy => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>yyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxx => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>yyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxy => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>yyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyx => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>yyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyy => new(y, y, y, y);

    /// <summary>
    /// Gets the <c>rr</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 rr => new(x, x);

    /// <summary>
    /// Gets or sets the <c>rg</c> swizzle of this vector.
    /// </summary>
    public Float2 rg
    {
        readonly get => new(x, y);
        set
        {
            x = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>gr</c> swizzle of this vector.
    /// </summary>
    public Float2 gr
    {
        readonly get => new(y, x);
        set
        {
            y = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>gg</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 gg => new(y, y);

    /// <summary>
    /// Gets the <c>rrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rrr => new(x, x, x);

    /// <summary>
    /// Gets the <c>rrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rrg => new(x, x, y);

    /// <summary>
    /// Gets the <c>rgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rgr => new(x, y, x);

    /// <summary>
    /// Gets the <c>rgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rgg => new(x, y, y);

    /// <summary>
    /// Gets the <c>grr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 grr => new(y, x, x);

    /// <summary>
    /// Gets the <c>grg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 grg => new(y, x, y);

    /// <summary>
    /// Gets the <c>ggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ggr => new(y, y, x);

    /// <summary>
    /// Gets the <c>ggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ggg => new(y, y, y);

    /// <summary>
    /// Gets the <c>rrrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrrr => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>rrrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrrg => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>rrgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrgr => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>rrgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrgg => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>rgrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgrr => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>rgrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgrg => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>rggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rggr => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>rggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rggg => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>grrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grrr => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>grrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grrg => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>grgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grgr => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>grgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grgg => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>ggrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggrr => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>ggrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggrg => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>gggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gggr => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>gggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gggg => new(y, y, y, y);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator +(Float2 left, Float2 right) => new(left.x + right.x, left.y + right.y);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator +(Float2 left, float right) => new(left.x + right, left.y + right);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator +(float left, Float2 right) => new(left + right.x, left + right.y);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator -(Float2 left, Float2 right) => new(left.x - right.x, left.y - right.y);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator -(Float2 left, float right) => new(left.x - right, left.y - right);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator -(float left, Float2 right) => new(left - right.x, left - right.y);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator *(Float2 left, Float2 right) => new(left.x * right.x, left.y * right.y);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator *(Float2 left, float right) => new(left.x * right, left.y * right);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator *(float left, Float2 right) => new(left * right.x, left * right.y);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator /(Float2 left, Float2 right) => new(left.x / right.x, left.y / right.y);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator /(Float2 left, float right) => new(left.x / right, left.y / right);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator /(float left, Float2 right) => new(left / right.x, left / right.y);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator %(Float2 left, Float2 right) => new(left.x % right.x, left.y % right.y);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator %(Float2 left, float right) => new(left.x % right, left.y % right);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float2 operator %(float left, Float2 right) => new(left % right.x, left % right.y);

    /// <summary>
    /// Negates every component of a vector.
    /// </summary>
    /// <param name="value">The vector to negate.</param>
    /// <returns>The component-wise negation of <paramref name="value"/>.</returns>
    public static Float2 operator -(Float2 value) => new(-value.x, -value.y);

    /// <summary>
    /// Converts a scalar to a <see cref="Float2"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator Float2(float value) => new(value);

    /// <summary>
    /// Converts a <see cref="Int2"/> to a <see cref="Float2"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float2(Int2 value) => new((float)value.x, (float)value.y);

    /// <summary>
    /// Converts a <see cref="UInt2"/> to a <see cref="Float2"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float2(UInt2 value) => new((float)value.x, (float)value.y);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="Float2"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(Float2 other) => x.Equals(other.x) && y.Equals(other.y);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="Float2"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is Float2 other && Equals(other);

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
