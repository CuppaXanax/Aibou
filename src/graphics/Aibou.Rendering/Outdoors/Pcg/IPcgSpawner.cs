namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Creates tile-owned resources from generated points.</summary>
public interface IPcgSpawner
{
    /// <summary>Spawns a batch of points for one tile.</summary>
    IPcgSpawnBatch Spawn(ReadOnlySpan<PcgPoint> points, in PcgTileContext context);
}

