namespace Aibou.Drawing;

/// <summary>A 5-by-4 color transform matrix.</summary>
public readonly struct DrawingColorMatrix(
    float m11, float m12, float m13, float m14, float m21, float m22, float m23, float m24,
    float m31, float m32, float m33, float m34, float m41, float m42, float m43, float m44,
    float m51, float m52, float m53, float m54) : IEquatable<DrawingColorMatrix>
{
    /// <summary>Gets row 1, column 1.</summary>
    public readonly float M11 = m11;
    /// <summary>Gets row 1, column 2.</summary>
    public readonly float M12 = m12;
    /// <summary>Gets row 1, column 3.</summary>
    public readonly float M13 = m13;
    /// <summary>Gets row 1, column 4.</summary>
    public readonly float M14 = m14;
    /// <summary>Gets row 2, column 1.</summary>
    public readonly float M21 = m21;
    /// <summary>Gets row 2, column 2.</summary>
    public readonly float M22 = m22;
    /// <summary>Gets row 2, column 3.</summary>
    public readonly float M23 = m23;
    /// <summary>Gets row 2, column 4.</summary>
    public readonly float M24 = m24;
    /// <summary>Gets row 3, column 1.</summary>
    public readonly float M31 = m31;
    /// <summary>Gets row 3, column 2.</summary>
    public readonly float M32 = m32;
    /// <summary>Gets row 3, column 3.</summary>
    public readonly float M33 = m33;
    /// <summary>Gets row 3, column 4.</summary>
    public readonly float M34 = m34;
    /// <summary>Gets row 4, column 1.</summary>
    public readonly float M41 = m41;
    /// <summary>Gets row 4, column 2.</summary>
    public readonly float M42 = m42;
    /// <summary>Gets row 4, column 3.</summary>
    public readonly float M43 = m43;
    /// <summary>Gets row 4, column 4.</summary>
    public readonly float M44 = m44;
    /// <summary>Gets row 5, column 1.</summary>
    public readonly float M51 = m51;
    /// <summary>Gets row 5, column 2.</summary>
    public readonly float M52 = m52;
    /// <summary>Gets row 5, column 3.</summary>
    public readonly float M53 = m53;
    /// <summary>Gets row 5, column 4.</summary>
    public readonly float M54 = m54;
    /// <summary>Identity color transform.</summary>
    public static DrawingColorMatrix Identity => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0);
    /// <summary>Converts to grayscale.</summary>
    public static DrawingColorMatrix Grayscale => new(.2126f, .2126f, .2126f, 0, .7152f, .7152f, .7152f, 0, .0722f, .0722f, .0722f, 0, 0, 0, 0, 1, 0, 0, 0, 0);
    /// <summary>Applies a sepia tone.</summary>
    public static DrawingColorMatrix Sepia => new(.393f, .349f, .272f, 0, .769f, .686f, .534f, 0, .189f, .168f, .131f, 0, 0, 0, 0, 1, 0, 0, 0, 0);
    /// <summary>Creates a saturation adjustment.</summary>
    public static DrawingColorMatrix Saturation(float amount)
    {
        float inv = 1 - amount, r = .2126f * inv, g = .7152f * inv, b = .0722f * inv;
        return new(r + amount, g, b, 0, r, g + amount, b, 0, r, g, b + amount, 0, 0, 0, 0, 1, 0, 0, 0, 0);
    }

    /// <inheritdoc />
    public bool Equals(DrawingColorMatrix other) =>
        M11.Equals(other.M11) && M12.Equals(other.M12) && M13.Equals(other.M13) && M14.Equals(other.M14) &&
        M21.Equals(other.M21) && M22.Equals(other.M22) && M23.Equals(other.M23) && M24.Equals(other.M24) &&
        M31.Equals(other.M31) && M32.Equals(other.M32) && M33.Equals(other.M33) && M34.Equals(other.M34) &&
        M41.Equals(other.M41) && M42.Equals(other.M42) && M43.Equals(other.M43) && M44.Equals(other.M44) &&
        M51.Equals(other.M51) && M52.Equals(other.M52) && M53.Equals(other.M53) && M54.Equals(other.M54);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingColorMatrix other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(M11);
        hash.Add(M12);
        hash.Add(M13);
        hash.Add(M14);
        hash.Add(M21);
        hash.Add(M22);
        hash.Add(M23);
        hash.Add(M24);
        hash.Add(M31);
        hash.Add(M32);
        hash.Add(M33);
        hash.Add(M34);
        hash.Add(M41);
        hash.Add(M42);
        hash.Add(M43);
        hash.Add(M44);
        hash.Add(M51);
        hash.Add(M52);
        hash.Add(M53);
        hash.Add(M54);
        return hash.ToHashCode();
    }
    /// <summary>Compares two matrices for equality.</summary>
    public static bool operator ==(DrawingColorMatrix left, DrawingColorMatrix right) => left.Equals(right);
    /// <summary>Compares two matrices for inequality.</summary>
    public static bool operator !=(DrawingColorMatrix left, DrawingColorMatrix right) => !left.Equals(right);
}
