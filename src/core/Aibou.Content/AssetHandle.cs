namespace Aibou.Content;

/// <summary>Typed generational identifier for a content-manager asset; the generation prevents a reused slot from validating an old handle.</summary>
public readonly struct AssetHandle<T> : IEquatable<AssetHandle<T>>
{
    /// <summary>The ID.</summary>
    public readonly uint Id;
    /// <summary>The generation.</summary>
    public readonly uint Generation;

    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static AssetHandle<T> Invalid => default;
    /// <summary>Returns <see langword="true"/> when <see cref="Id"/> is nonzero; it does not verify that this generation is still loaded by a content manager.</summary>
    public bool IsValid => Id != 0;

    /// <summary>Initializes a new instance of <see cref="AssetHandle{T}"/>.</summary>
    public AssetHandle(uint id, uint generation = 1)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>Determines whether the specified value is equal to this instance.</summary>
    public bool Equals(AssetHandle<T> other) => Id == other.Id && Generation == other.Generation;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AssetHandle<T> other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);
    /// <summary>Determines whether two instances are equal.</summary>
    public static bool operator ==(AssetHandle<T> a, AssetHandle<T> b) => a.Equals(b);
    /// <summary>Determines whether two instances are not equal.</summary>
    public static bool operator !=(AssetHandle<T> a, AssetHandle<T> b) => !a.Equals(b);
    /// <inheritdoc />
    public override string ToString() => IsValid ? $"Asset<{typeof(T).Name}>({Id}:g{Generation})" : $"Asset<{typeof(T).Name}>(Invalid)";
}
