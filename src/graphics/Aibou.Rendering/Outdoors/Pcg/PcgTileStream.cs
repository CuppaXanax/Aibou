using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Runs a graph on streamed tile loads and evicts its scene instances with that tile.</summary>
public sealed class PcgTileStream : IDisposable
{
    private readonly float _tileSize;
    private readonly PcgGraph _graph;
    private readonly IPcgSpawner _spawner;
    private readonly Func<double, double, float> _height;
    private readonly Func<double, double, TerrainBiomeWeights>? _biomes;
    private readonly Func<double, double, float>? _waterDepth;
    private readonly OutdoorTileStream _stream;

    /// <summary>Creates a stream that evaluates a graph and owns scene instances for each resident tile.</summary>
    /// <param name="tileSize">Width and depth of a tile.</param>
    /// <param name="radius">Resident tile radius from the camera tile.</param>
    /// <param name="graph">Reusable deterministic graph.</param>
    /// <param name="scene">Scene receiving spawned instances.</param>
    /// <param name="mesh">Shared prototype mesh.</param>
    /// <param name="material">Shared prototype material.</param>
    /// <param name="height">Global terrain height sampler.</param>
    /// <param name="biomes">Optional global biome weights.</param>
    /// <param name="waterDepth">Optional global water depth.</param>
    public PcgTileStream(float tileSize, int radius, PcgGraph graph, RenderScene scene,
        AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> material,
        Func<double, double, float> height,
        Func<double, double, TerrainBiomeWeights>? biomes = null,
        Func<double, double, float>? waterDepth = null)
        : this(tileSize, radius, graph, CreateSinglePrototypeSpawner(scene, mesh, material),
            height, biomes, waterDepth)
    {
    }

    /// <summary>Creates a stream that delegates each resident tile to a custom spawner.</summary>
    public PcgTileStream(float tileSize, int radius, PcgGraph graph, IPcgSpawner spawner,
        Func<double, double, float> height,
        Func<double, double, TerrainBiomeWeights>? biomes = null,
        Func<double, double, float>? waterDepth = null)
    {
        if (!float.IsFinite(tileSize) || tileSize <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(tileSize));
        }

        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _spawner = spawner ?? throw new ArgumentNullException(nameof(spawner));
        _height = height ?? throw new ArgumentNullException(nameof(height));
        _biomes = biomes;
        _waterDepth = waterDepth;
        _tileSize = tileSize;
        _stream = new OutdoorTileStream(tileSize, radius, LoadTile);
    }

    private static PcgWeightedPrototypeSpawner CreateSinglePrototypeSpawner(RenderScene scene,
        AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> material)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new PcgWeightedPrototypeSpawner(scene, new PcgWeightedPrototype(mesh, material, 1f));
    }

    /// <summary>Number of currently resident generated tiles.</summary>
    public int ResidentCount => _stream.ResidentCount;

    /// <summary>Updates residency around the camera and rebases spawned instances to the current origin.</summary>
    public void Update(Vector3 localCamera, WorldOrigin origin) => _stream.Update(localCamera, origin);

    /// <summary>Evicts all owned tile instances.</summary>
    public void Dispose() => _stream.Dispose();

    private SpawnBatchOwnership LoadTile(long tileX, long tileZ, Vector3 translation)
    {
        double x = tileX * (double)_tileSize;
        double z = tileZ * (double)_tileSize;
        var tile = new PcgTileContext(x, z, _tileSize, _height, biomes: _biomes,
            waterDepth: _waterDepth, renderTranslation: translation);
        using var points = new PcgPointBuffer();
        _graph.Execute(tile, points);
        IPcgSpawnBatch batch = _spawner.Spawn(points.Span, in tile);
        return new SpawnBatchOwnership(batch);
    }

    private sealed class SpawnBatchOwnership(IPcgSpawnBatch batch) : IDisposable
    {
        private readonly IPcgSpawnBatch _batch = batch;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                _batch.Evict();
            }
            finally
            {
                _batch.Dispose();
            }
        }
    }
}
