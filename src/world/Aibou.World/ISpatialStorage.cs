namespace Aibou.World;

/// <summary>
/// Defines a pluggable spatial transform storage backend synchronized with an <see cref="EntityRegistry"/>.
/// </summary>
public interface ISpatialStorage
{
    /// <summary>Performs the on allocated operation.</summary>
    void OnAllocated(int slot);
    /// <summary>Performs the on freed operation.</summary>
    void OnFreed(int slot);
    /// <summary>Performs the free all operation.</summary>
    void FreeAll();
    /// <summary>Performs the propagate operation.</summary>
    void Propagate();
    /// <summary>Sets the parent.</summary>
    void SetParent(EntityId child, EntityId parent);
    /// <summary>Gets the access token.</summary>
    Type AccessToken { get; }
}
