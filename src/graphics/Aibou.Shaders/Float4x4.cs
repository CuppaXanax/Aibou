using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable 4x4 single-precision floating-point matrix that maps to HLSL <c>float4x4</c> and WGSL <c>mat4x4&lt;f32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Float4x4"/> stores four rows of type <see cref="Float4"/> sequentially. Constructors take values in row-major order and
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
public struct Float4x4 : IEquatable<Float4x4>
{
    private Float4 _row0;
    private Float4 _row1;
    private Float4 _row2;
    private Float4 _row3;

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4x4"/> structure from row vectors.
    /// </summary>
    /// <param name="row0">Row 0 of the matrix.</param>
    /// <param name="row1">Row 1 of the matrix.</param>
    /// <param name="row2">Row 2 of the matrix.</param>
    /// <param name="row3">Row 3 of the matrix.</param>
    public Float4x4(Float4 row0, Float4 row1, Float4 row2, Float4 row3)
    {
        _row0 = row0;
        _row1 = row1;
        _row2 = row2;
        _row3 = row3;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4x4"/> structure from scalars in row-major order.
    /// </summary>
    /// <param name="m00">The element at row 0, column 0.</param>
    /// <param name="m01">The element at row 0, column 1.</param>
    /// <param name="m02">The element at row 0, column 2.</param>
    /// <param name="m03">The element at row 0, column 3.</param>
    /// <param name="m10">The element at row 1, column 0.</param>
    /// <param name="m11">The element at row 1, column 1.</param>
    /// <param name="m12">The element at row 1, column 2.</param>
    /// <param name="m13">The element at row 1, column 3.</param>
    /// <param name="m20">The element at row 2, column 0.</param>
    /// <param name="m21">The element at row 2, column 1.</param>
    /// <param name="m22">The element at row 2, column 2.</param>
    /// <param name="m23">The element at row 2, column 3.</param>
    /// <param name="m30">The element at row 3, column 0.</param>
    /// <param name="m31">The element at row 3, column 1.</param>
    /// <param name="m32">The element at row 3, column 2.</param>
    /// <param name="m33">The element at row 3, column 3.</param>
    public Float4x4(float m00, float m01, float m02, float m03, float m10, float m11, float m12, float m13, float m20, float m21, float m22, float m23, float m30, float m31, float m32, float m33)
    {
        _row0 = new Float4(m00, m01, m02, m03);
        _row1 = new Float4(m10, m11, m12, m13);
        _row2 = new Float4(m20, m21, m22, m23);
        _row3 = new Float4(m30, m31, m32, m33);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4x4"/> structure with every element set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every element.</param>
    public Float4x4(float value)
    {
        _row0 = new Float4(value);
        _row1 = new Float4(value);
        _row2 = new Float4(value);
        _row3 = new Float4(value);
    }

    /// <summary>
    /// Gets the identity matrix.
    /// </summary>
    public static Float4x4 Identity => new(1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f);

    /// <summary>
    /// Gets or sets the row at the specified index.
    /// </summary>
    /// <param name="row">The zero-based row index, from 0 to 3.</param>
    /// <returns>The row at <paramref name="row"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> is less than 0 or greater than 3.</exception>
    public Float4 this[int row]
    {
        readonly get => row switch
        {
            0 => _row0,
            1 => _row1,
            2 => _row2,
            3 => _row3,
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
                case 3:
                    _row3 = value;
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
    public static Float4x4 operator +(Float4x4 left, Float4x4 right) => new(left._row0 + right._row0, left._row1 + right._row1, left._row2 + right._row2, left._row3 + right._row3);

    /// <summary>
    /// Subtracts two matrices element-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The element-wise result.</returns>
    public static Float4x4 operator -(Float4x4 left, Float4x4 right) => new(left._row0 - right._row0, left._row1 - right._row1, left._row2 - right._row2, left._row3 - right._row3);

    /// <summary>
    /// Multiplies two matrices element-wise. This is not a matrix product; use <see cref="ShaderMath.Mul(Float4x4, Float4x4)"/> instead.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The element-wise result.</returns>
    public static Float4x4 operator *(Float4x4 left, Float4x4 right) => new(left._row0 * right._row0, left._row1 * right._row1, left._row2 * right._row2, left._row3 * right._row3);

    /// <summary>
    /// Multiplies every element of a matrix by a scalar.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The scaled matrix.</returns>
    public static Float4x4 operator *(Float4x4 left, float right) => new(left._row0 * right, left._row1 * right, left._row2 * right, left._row3 * right);

    /// <summary>
    /// Multiplies every element of a matrix by a scalar.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The scaled matrix.</returns>
    public static Float4x4 operator *(float left, Float4x4 right) => new(right._row0 * left, right._row1 * left, right._row2 * left, right._row3 * left);

    /// <summary>
    /// Negates every element of a matrix.
    /// </summary>
    /// <param name="value">The matrix to negate.</param>
    /// <returns>The negated matrix.</returns>
    public static Float4x4 operator -(Float4x4 value) => new(-value._row0, -value._row1, -value._row2, -value._row3);

    /// <summary>
    /// Determines whether this matrix is equal to another <see cref="Float4x4"/>.
    /// </summary>
    /// <param name="other">The matrix to compare with.</param>
    /// <returns><see langword="true"/> if every element is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(Float4x4 other) => _row0.Equals(other._row0) && _row1.Equals(other._row1) && _row2.Equals(other._row2) && _row3.Equals(other._row3);

    /// <summary>
    /// Determines whether this matrix is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="Float4x4"/> equal to this matrix; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is Float4x4 other && Equals(other);

    /// <summary>
    /// Returns the hash code for this matrix.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override readonly int GetHashCode() => HashCode.Combine(_row0, _row1, _row2, _row3);

    /// <summary>
    /// Returns a string that represents this matrix.
    /// </summary>
    /// <returns>The rows of the matrix enclosed in braces.</returns>
    public override readonly string ToString() => $"{{{_row0}, {_row1}, {_row2}, {_row3}}}";
}
