namespace Aibou.Rendering.Materials;

/// <summary>
/// Opaque, allocation-free handle identifying a parameter slot within a <see cref="MaterialTemplate"/>.
/// </summary>
public readonly struct MaterialParamId : IEquatable<MaterialParamId>
{
    /// <summary>
    /// Represents an invalid parameter identifier.
    /// </summary>
    public static readonly MaterialParamId Invalid;

    /// <summary>
    /// Gets the zero-based parameter index or custom scalar slot.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets the byte offset within <see cref="MaterialGpuParams"/> (or element offset for custom scalars).
    /// </summary>
    public int ByteOffset { get; }

    /// <summary>
    /// Gets the parameter storage kind.
    /// </summary>
    public MaterialParamKind Kind { get; }

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="Kind"/> is not <see cref="MaterialParamKind.None"/>; it does not verify the slot against a particular template.
    /// </summary>
    public bool IsValid => Kind != MaterialParamKind.None;

    /// <summary>
    /// Initializes a new <see cref="MaterialParamId"/>.
    /// </summary>
    /// <param name="index">The parameter index.</param>
    /// <param name="byteOffset">The byte offset in <see cref="MaterialGpuParams"/>.</param>
    /// <param name="kind">The parameter storage kind.</param>
    public MaterialParamId(int index, int byteOffset, MaterialParamKind kind)
    {
        Index = index;
        ByteOffset = byteOffset;
        Kind = kind;
    }

    /// <inheritdoc />
    public bool Equals(MaterialParamId other) =>
        Index == other.Index && ByteOffset == other.ByteOffset && Kind == other.Kind;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MaterialParamId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Index, ByteOffset, (int)Kind);

    /// <summary>
    /// Compares two parameter identifiers for equality.
    /// </summary>
    public static bool operator ==(MaterialParamId left, MaterialParamId right) => left.Equals(right);

    /// <summary>
    /// Compares two parameter identifiers for inequality.
    /// </summary>
    public static bool operator !=(MaterialParamId left, MaterialParamId right) => !left.Equals(right);
}
