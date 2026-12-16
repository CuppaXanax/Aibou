namespace Aibou.World;

/// <summary>
/// Defines a pluggable spatial transform storage backend synchronized with an <see cref="EntityRegistry"/>.
/// </summary>
public interface ISpatialStorage
{
    /// <summary>Initializes per-entity storage when the registry allocates a slot.</summary>
    void OnAllocated(int slot);
    /// <summary>Clears per-entity storage when the registry releases a slot.</summary>
    void OnFreed(int slot);
    /// <summary>Releases all allocated entries and resets the storage.</summary>
    void FreeAll();
    /// <summary>Propagates local transforms through the hierarchy to compute world transforms.</summary>
    void Propagate();
    /// <summary>Sets the parent.</summary>
    void SetParent(EntityId child, EntityId parent);
    /// <summary>Gets the access token.</summary>
    Type AccessToken { get; }
}
