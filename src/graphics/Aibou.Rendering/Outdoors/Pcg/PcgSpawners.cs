using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Spawns point transforms into the outdoor RenderScene path and removes them with their tile.</summary>
public static class PcgSceneSpawner
{
    /// <summary>Adds one scene instance per point and returns a disposable tile ownership handle.</summary>
    /// <param name="scene">Scene receiving instances.</param>
    /// <param name="points">Generated tile-local placements.</param>
    /// <param name="mesh">Shared prototype mesh.</param>
    /// <param name="material">Shared prototype material.</param>
    /// <param name="tileTranslation">Tile-local-to-render-origin translation.</param>
    public static IDisposable Spawn(RenderScene scene, PcgPointBuffer points, AssetHandle<AibouMesh> mesh,
        AssetHandle<AibouMaterial> material, Vector3 tileTranslation)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(points);
        if (!mesh.IsValid || !material.IsValid)
        {
            throw new ArgumentException("Spawn assets must be registered.");
        }
        var ids = new uint[points.Count];
        int added = 0;
        try
        {
            foreach (ref readonly PcgPoint point in points.Span)
            {
                Matrix4x4 rotation = Matrix4x4.CreateFromYawPitchRoll(point.Rotation.Y, point.Rotation.X, point.Rotation.Z);
                Matrix4x4 transform = Matrix4x4.CreateScale(point.Scale) * rotation *
                    Matrix4x4.CreateTranslation(point.Position + tileTranslation);
                ids[added++] = scene.AddInstance(mesh, material, transform);
            }
            return new SpawnedInstances(scene, ids, added);
        }
        catch
        {
            for (int i = 0; i < added; i++)
            {
                scene.RemoveInstance(ids[i]);
            }

            throw;
        }
    }

    private sealed class SpawnedInstances(RenderScene scene, uint[] ids, int count) : IDisposable
    {
        private RenderScene? _scene = scene;
        public void Dispose()
        {
            RenderScene? target = Interlocked.Exchange(ref _scene, null);
            if (target is null)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                target.RemoveInstance(ids[i]);
            }
        }
    }
}

