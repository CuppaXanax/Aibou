using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>Row-major matrix; use ShaderMath.Mul for products.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Float2x2(Float2 row0, Float2 row1) : IEquatable<Float2x2>
{
    private Float2 _row0 = row0;
    private Float2 _row1 = row1;

    /// <summary>Constructs from row-major elements.</summary>
    public Float2x2(float m00, float m01, float m10, float m11) : this(new Float2(m00, m01), new Float2(m10, m11)) { }
    /// <summary>Fills every element with the given value.</summary>
    public Float2x2(float value) : this(new Float2(value), new Float2(value)) { }
    /// <summary>The identity matrix.</summary>
    public static Float2x2 Identity => new(1, 0, 0, 1);
    /// <summary>Accesses a matrix row.</summary>
    public Float2 this[int row]
    {
        readonly get => row switch { 0 => _row0, 1 => _row1, _ => throw new ArgumentOutOfRangeException(nameof(row)) };
        set
        {
            if (row == 0)
            {
                _row0 = value;
            }
            else if (row == 1)
            {
                _row1 = value;
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(row));
            }
        }
    }
    /// <inheritdoc/>
    public readonly bool Equals(Float2x2 other) => _row0.Equals(other._row0) && _row1.Equals(other._row1);
    /// <inheritdoc/>
    public override readonly bool Equals(object? obj) => obj is Float2x2 other && Equals(other);
    /// <inheritdoc/>
    public override readonly int GetHashCode() => HashCode.Combine(_row0, _row1);
    /// <summary>Compares all elements.</summary>
    public static bool operator ==(Float2x2 left, Float2x2 right) => left.Equals(right);
    /// <summary>Compares all elements.</summary>
    public static bool operator !=(Float2x2 left, Float2x2 right) => !left.Equals(right);
}
