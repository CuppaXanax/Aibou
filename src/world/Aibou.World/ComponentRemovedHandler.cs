namespace Aibou.World;

/// <summary>
/// Represents a callback invoked when an unmanaged component of type <typeparamref name="T"/> is removed from an entity or cleared from a <see cref="ComponentTable{T}"/>.
/// </summary>
public delegate void ComponentRemovedHandler<T>(EntityId entity, ref T component) where T : unmanaged;
