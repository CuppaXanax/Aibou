namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>A tile-owned spawn batch that removes its resources when evicted.</summary>
public interface IPCGSpawnBatch : IDisposable
{
    /// <summary>Removes all resources owned by this batch. Repeated calls must be harmless.</summary>
    void Evict();
}
