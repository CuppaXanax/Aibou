using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable 3x3 single-precision floating-point matrix that maps to HLSL <c>float3x3</c> and WGSL <c>mat3x3&lt;f32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Float3x3"/> stores three rows of type <see cref="Float3"/> sequentially. Constructors take values in row-major order and
/// the indexer returns a row, which matches HLSL semantics. The Aibou shader generator reorders constructor arguments and indexer
/// accesses for WGSL so that the logical matrix is identical in both languages.
/// </para>
/// <para>
/// The <c>*</c> operator performs component-wise multiplication, like HLSL. Use <see cref="ShaderMath.Mul(Float4, Float4x4)"/>
/// and its overloads for matrix products; the generator reports <c>AIBOU030</c> when <c>*</c> is applied to two matrices or to a
/// matrix and a vector inside a shader.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct Float3x3 : IEquatable<Float3x3>
{
    private Float3 _row0;
    private Float3 _row1;
    private Float3 _row2;

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3x3"/> structure from row vectors.
    /// </summary>
    /// <param name="row0">Row 0 of the matrix.</param>
    /// <param name="row1">Row 1 of the matrix.</param>
    /// <param name="row2">Row 2 of the matrix.</param>
    public Float3x3(Float3 row0, Float3 row1, Float3 row2)
    {
        _row0 = row0;
        _row1 = row1;
        _row2 = row2;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3x3"/> structure from scalars in row-major order.
    /// </summary>
    /// <param name="m00">The element at row 0, column 0.</param>
    /// <param name="m01">The element at row 0, column 1.</param>
    /// <param name="m02">The element at row 0, column 2.</param>
    /// <param name="m10">The element at row 1, column 0.</param>
    /// <param name="m11">The element at row 1, column 1.</param>
    /// <param name="m12">The element at row 1, column 2.</param>
    /// <param name="m20">The element at row 2, column 0.</param>
    /// <param name="m21">The element at row 2, column 1.</param>
    /// <param name="m22">The element at row 2, column 2.</param>
    public Float3x3(float m00, float m01, float m02, float m10, float m11, float m12, float m20, float m21, float m22)
    {
        _row0 = new Float3(m00, m01, m02);
        _row1 = new Float3(m10, m11, m12);
        _row2 = new Float3(m20, m21, m22);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3x3"/> structure with every element set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every element.</param>
    public Float3x3(float value)
    {
        _row0 = new Float3(value);
        _row1 = new Float3(value);
        _row2 = new Float3(value);
    }

    /// <summary>
    /// Gets the identity matrix.
    /// </summary>
    public static Float3x3 Identity => new(1.0f, 0.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 1.0f);

    /// <summary>
    /// Gets or sets the row at the specified index.
    /// </summary>
    /// <param name="row">The zero-based row index, from 0 to 2.</param>
    /// <returns>The row at <paramref name="row"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> is less than 0 or greater than 2.</exception>
    public Float3 this[int row]
    {
        readonly get => row switch
        {
            0 => _row0,
            1 => _row1,
            2 => _row2,
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
        set
        {
            switch (row)
            {
                case 0:
                    _row0 = value;
                    break;
                case 1:
                    _row1 = value;
                    break;
                case 2:
                    _row2 = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(row));
            }
        }
    }

    /// <summary>
    /// Adds two matrices element-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The element-wise result.</returns>
    public static Float3x3 operator +(Float3x3 left, Float3x3 right) => new(left._row0 + right._row0, left._row1 + right._row1, left._row2 + right._row2);

    /// <summary>
    /// Subtracts two matrices element-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The element-wise result.</returns>
    public static Float3x3 operator -(Float3x3 left, Float3x3 right) => new(left._row0 - right._row0, left._row1 - right._row1, left._row2 - right._row2);

    /// <summary>
    /// Multiplies two matrices element-wise. This is not a matrix product; use <see cref="ShaderMath.Mul(Float3x3, Float3x3)"/> instead.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The element-wise result.</returns>
    public static Float3x3 operator *(Float3x3 left, Float3x3 right) => new(left._row0 * right._row0, left._row1 * right._row1, left._row2 * right._row2);

    /// <summary>
    /// Multiplies every element of a matrix by a scalar.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The scaled matrix.</returns>
    public static Float3x3 operator *(Float3x3 left, float right) => new(left._row0 * right, left._row1 * right, left._row2 * right);

    /// <summary>
    /// Multiplies every element of a matrix by a scalar.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The scaled matrix.</returns>
    public static Float3x3 operator *(float left, Float3x3 right) => new(right._row0 * left, right._row1 * left, right._row2 * left);

    /// <summary>
    /// Negates every element of a matrix.
    /// </summary>
    /// <param name="value">The matrix to negate.</param>
    /// <returns>The negated matrix.</returns>
    public static Float3x3 operator -(Float3x3 value) => new(-value._row0, -value._row1, -value._row2);

    /// <summary>
    /// Determines whether this matrix is equal to another <see cref="Float3x3"/>.
    /// </summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <returns><see langword="true"/> if every element is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(Float3x3 other) => _row0.Equals(other._row0) && _row1.Equals(other._row1) && _row2.Equals(other._row2);

    /// <summary>
    /// Determines whether this matrix is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="Float3x3"/> equal to this matrix; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is Float3x3 other && Equals(other);

    /// <summary>
    /// Returns the hash code for this matrix.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override readonly int GetHashCode() => HashCode.Combine(_row0, _row1, _row2);

    /// <summary>
    /// Returns a string that represents this matrix.
    /// </summary>
    /// <returns>The rows of the matrix enclosed in braces.</returns>
    public override readonly string ToString() => $"{{{_row0}, {_row1}, {_row2}}}";
}
