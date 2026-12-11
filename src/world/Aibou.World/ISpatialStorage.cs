namespace Aibou.World;

/// <summary>
/// Defines a pluggable spatial transform storage backend synchronized with an <see cref="EntityRegistry"/>.
/// </summary>
public interface ISpatialStorage
{
    void OnAllocated(int slot);
    void OnFreed(int slot);
    void FreeAll();
    void Propagate();
    void SetParent(EntityId child, EntityId parent);
    Type AccessToken { get; }
}
