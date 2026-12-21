namespace Aibou.Drawing;

/// <summary>An immutable set of OpenType variation coordinates.</summary>
public sealed class DrawingFontVariations : IEquatable<DrawingFontVariations>
{
    private readonly DrawingFontVariation[] _coordinates;

    /// <summary>Creates a coordinate set, copied and ordered by axis tag.</summary>
    public DrawingFontVariations(ReadOnlySpan<DrawingFontVariation> coordinates)
    {
        _coordinates = coordinates.ToArray();
        Array.Sort(_coordinates, static (left, right) => left.AxisTag.CompareTo(right.AxisTag));
        for (int i = 1; i < _coordinates.Length; i++)
        {
            if (_coordinates[i - 1].AxisTag == _coordinates[i].AxisTag)
            {
                throw new ArgumentException("Variation axis tags must be unique.", nameof(coordinates));
            }
        }
    }

    /// <summary>Gets the empty coordinate set.</summary>
    public static DrawingFontVariations Empty { get; } = new([]);
    /// <summary>Gets the number of coordinates.</summary>
    public int Count => _coordinates.Length;
    /// <summary>Gets the coordinates as a read-only span.</summary>
    public ReadOnlySpan<DrawingFontVariation> Coordinates => _coordinates;

    /// <inheritdoc />
    public bool Equals(DrawingFontVariations? other) =>
        ReferenceEquals(this, other) || other is not null && Coordinates.SequenceEqual(other.Coordinates);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingFontVariations other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (DrawingFontVariation coordinate in _coordinates)
        {
            hash.Add(coordinate);
        }
        return hash.ToHashCode();
    }
}
