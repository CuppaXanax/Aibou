namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Creates tile-owned resources from generated points.</summary>
public interface IPCGSpawner
{
    /// <summary>Spawns a batch of points for one tile.</summary>
    IPCGSpawnBatch Spawn(ReadOnlySpan<PCGPoint> points, in PCGTileContext context);
}

