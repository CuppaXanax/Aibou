using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Outdoors;

/// <summary>Streams a square of procedural landscape into a render scene, reusing mesh slots between frames.</summary>
public sealed class TerrainStream : IDisposable
{
    private readonly TerrainRecipe _recipe;
    private readonly ContentManager _content;
    private readonly RenderScene _scene;
    private readonly int _size;
    private readonly int _segments;
    private readonly int _radius;
    private readonly int _maxLod;
    private readonly Slot[] _slots;
    private readonly HashSet<(long X, long Z)> _dirtyTiles = [];
    private (long X, long Z)? _center;
    private bool _disposed;

    private sealed class Slot
    {
        public (long X, long Z, int Lod)? Key;
        public readonly List<AssetHandle<AibouMesh>> Meshes = [];
        public readonly List<uint> Instances = [];
    }

    /// <summary>Creates a stream with power-of-two edge subdivisions. Each logarithmic camera ring doubles
    /// its interior sample spacing, up to maxLod. The caller owns and retains the recipe's materials.</summary>
    public TerrainStream(TerrainRecipe recipe, ContentManager content, RenderScene scene,
        int size, int segments, int radius, int maxLod)
    {
        TerrainRecipe.ValidateGrid(size, segments, maxLod);
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        _recipe = recipe ?? throw new ArgumentNullException(nameof(recipe));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _size = size;
        _segments = segments;
        _radius = radius;
        _maxLod = maxLod;
        int width = checked(radius * 2 + 1);
        _slots = new Slot[checked(width * width)];
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i] = new();
        }
    }

    /// <summary>Refreshes changed tiles before rendering. Returns the number rebuilt, zero when stationary.</summary>
    public int Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var origin = _scene.Origin;
        var camera = _scene.Camera.Position;
        long cx = checked((long)Math.Floor((origin.X + camera.X) / _size));
        long cz = checked((long)Math.Floor((origin.Z + camera.Z) / _size));
        if (_center == (cx, cz) && _dirtyTiles.Count == 0)
        {
            return 0;
        }
        _center = null;
        int width = 2 * _radius + 1;
        int rebuilt = 0;
        for (int dz = -_radius; dz <= _radius; dz++)
        {
            for (int dx = -_radius; dx <= _radius; dx++)
            {
                long x = checked(cx + dx), z = checked(cz + dz);
                int ring = Math.Max(Math.Abs(dx), Math.Abs(dz));
                int lod = Math.Min(_maxLod, BitOperations.Log2((uint)ring + 1));
                int column = (int)((x % width + width) % width);
                int row = (int)((z % width + width) % width);
                Slot slot = _slots[row * width + column];
                if (slot.Key == (x, z, lod) && !_dirtyTiles.Contains((x, z)))
                {
                    continue;
                }
                var batches = _recipe.BuildTile(x, z, _size, _segments, lod);
                var transform = Matrix4x4.CreateTranslation((float)(x * (double)_size - origin.X),
                    (float)-origin.Y, (float)(z * (double)_size - origin.Z));
                Clear(slot);
                for (int i = 0; i < batches.Count; i++)
                {
                    var batch = batches[i];
                    if (i == slot.Meshes.Count)
                    {
                        var handle = _content.RegisterMesh(batch.Mesh);
                        _content.Retain(handle);
                        slot.Meshes.Add(handle);
                    }
                    else
                    {
                        _content.UpdateGeneratedMesh(slot.Meshes[i], batch.Mesh);
                    }
                    slot.Instances.Add(_scene.AddInstance(slot.Meshes[i], batch.Material, transform,
                        batch.Mesh.MorphTargets.Length > 0 ? TerrainWind.Handle : default));
                }
                slot.Key = (x, z, lod);
                _dirtyTiles.Remove((x, z));
                rebuilt++;
            }
        }
        _dirtyTiles.RemoveWhere(tile =>
            tile.X < cx - _radius || tile.X > cx + _radius ||
            tile.Z < cz - _radius || tile.Z > cz + _radius);
        _center = (cx, cz);
        return rebuilt;
    }

    /// <summary>Invalidates a global tile so it and its LOD stitching neighbors remesh on the next update.</summary>
    public void InvalidateTile(long x, long z)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        for (long dz = -1; dz <= 1; dz++)
        {
            for (long dx = -1; dx <= 1; dx++)
        {
            _dirtyTiles.Add((checked(x + dx), checked(z + dz)));
        }
        }
    }

    private void Clear(Slot slot)
    {
        slot.Key = null;
        foreach (uint id in slot.Instances)
        {
            _scene.RemoveInstance(id);
        }
        slot.Instances.Clear();
    }

    /// <summary>Removes all owned instances and releases the stream's asset pins.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        foreach (Slot slot in _slots)
        {
            Clear(slot);
            foreach (var handle in slot.Meshes)
            {
                _content.Release(handle);
            }
            _dirtyTiles.Clear();
        }
    }
}
