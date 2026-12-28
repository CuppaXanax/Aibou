using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Spawns points using deterministic weighted selection among registered prototypes.</summary>
public sealed class PCGWeightedPrototypeSpawner : IPCGSpawner
{
    private readonly RenderScene _scene;
    private readonly PCGWeightedPrototype[] _prototypes;
    private readonly double _totalWeight;

    /// <summary>Creates a weighted spawner.</summary>
    public PCGWeightedPrototypeSpawner(RenderScene scene, params PCGWeightedPrototype[] prototypes)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        ArgumentNullException.ThrowIfNull(prototypes);
        if (prototypes.Length == 0)
        {
            throw new ArgumentException("At least one spawn prototype is required.", nameof(prototypes));
        }

        _prototypes = prototypes.ToArray();
        double total = 0d;
        foreach (PCGWeightedPrototype prototype in _prototypes)
        {
            if (!prototype.Mesh.IsValid || !prototype.Material.IsValid ||
                !float.IsFinite(prototype.Weight) || prototype.Weight < 0f)
            {
                throw new ArgumentException("Prototypes require registered assets and finite, nonnegative weights.", nameof(prototypes));
            }
            total += prototype.Weight;
        }

        if (!double.IsFinite(total) || total <= 0d)
        {
            throw new ArgumentException("Prototype weights must have a positive finite total.", nameof(prototypes));
        }

        _totalWeight = total;
    }

    /// <inheritdoc />
    public IPCGSpawnBatch Spawn(ReadOnlySpan<PCGPoint> points, in PCGTileContext context)
    {
        uint[] ids = new uint[points.Length];
        int added = 0;
        try
        {
            foreach (ref readonly PCGPoint point in points)
            {
                PCGWeightedPrototype prototype = Select(point.Seed);
                Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(
                    point.Rotation.Y, point.Rotation.X, point.Rotation.Z);
                Matrix4x4 transform = Matrix4x4.CreateScale(point.Scale) * rotation *
                    Matrix4x4.CreateTranslation(point.Position + context.RenderTranslation);
                ids[added++] = _scene.AddInstance(prototype.Mesh, prototype.Material, transform);
            }

            return new PCGSpawnedInstances(_scene, ids, added);
        }
        catch
        {
            for (int i = 0; i < added; i++)
            {
                _scene.RemoveInstance(ids[i]);
            }
            throw;
        }
    }

    private PCGWeightedPrototype Select(uint pointSeed)
    {
        double selection = (PCGGraph.Hash(pointSeed, 251, 503) >> 8) *
            (1d / 16777216d) * _totalWeight;
        foreach (PCGWeightedPrototype prototype in _prototypes)
        {
            if (selection < prototype.Weight)
            {
                return prototype;
            }
            selection -= prototype.Weight;
        }

        return _prototypes[^1];
    }
}
