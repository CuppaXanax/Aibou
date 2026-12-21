namespace Aibou.Drawing;

/// <summary>An immutable OpenType variation axis tag and design-space coordinate.</summary>
public readonly struct DrawingFontVariation : IEquatable<DrawingFontVariation>
{
    /// <summary>Creates a variation coordinate.</summary>
    /// <param name="axisTag">The four-byte OpenType axis tag in big-endian order.</param>
    /// <param name="value">The design-space coordinate.</param>
    public DrawingFontVariation(uint axisTag, float value)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        AxisTag = axisTag;
        Value = value;
    }

    /// <summary>Gets the four-byte OpenType axis tag in big-endian order.</summary>
    public uint AxisTag { get; }
    /// <summary>Gets the design-space coordinate.</summary>
    public float Value { get; }

    /// <inheritdoc />
    public bool Equals(DrawingFontVariation other) => AxisTag == other.AxisTag && Value.Equals(other.Value);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingFontVariation other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(AxisTag, Value);
    /// <summary>Determines whether two coordinates are equal.</summary>
    public static bool operator ==(DrawingFontVariation left, DrawingFontVariation right) => left.Equals(right);
    /// <summary>Determines whether two coordinates are not equal.</summary>
    public static bool operator !=(DrawingFontVariation left, DrawingFontVariation right) => !left.Equals(right);
}
