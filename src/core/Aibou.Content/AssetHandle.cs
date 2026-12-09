namespace Aibou.Content;

public readonly struct AssetHandle<T> : IEquatable<AssetHandle<T>>
{
    public readonly uint Id;
    public readonly uint Generation;

    public static AssetHandle<T> Invalid => default;
    public bool IsValid => Id != 0;

    public AssetHandle(uint id, uint generation = 1)
    {
        Id = id;
        Generation = generation;
    }

    public bool Equals(AssetHandle<T> other) => Id == other.Id && Generation == other.Generation;
    public override bool Equals(object? obj) => obj is AssetHandle<T> other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Id, Generation);
    public static bool operator ==(AssetHandle<T> a, AssetHandle<T> b) => a.Equals(b);
    public static bool operator !=(AssetHandle<T> a, AssetHandle<T> b) => !a.Equals(b);
    public override string ToString() => IsValid ? $"Asset<{typeof(T).Name}>({Id}:g{Generation})" : $"Asset<{typeof(T).Name}>(Invalid)";
}
