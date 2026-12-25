using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace Aibou.Rendering.Dynamic;

internal sealed class DynamicWorld : IDisposable
{
    private readonly Dictionary<uint, DynamicSurface> _surfaces = [];

    internal DynamicWorld(PathScene scene, PointLight[] points, SpotLight[] spots, DynamicSurface[]? surfaces = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Scene = scene;
        if (surfaces is not null)
        {
            foreach (var surface in surfaces)
            {
                Vector3 a = surface.Absorption;
                if (surface.Opacity is not (>= 0f and <= 1f) ||
                    !(surface.IndexOfRefraction >= 1f && float.IsFinite(surface.IndexOfRefraction)) ||
                    !(a.X >= 0f && a.Y >= 0f && a.Z >= 0f && float.IsFinite(a.X + a.Y + a.Z)))
                {
                    throw new ArgumentOutOfRangeException(nameof(surfaces));
                }
                _surfaces.Add(surface.MaterialId, surface);
            }
        }
        Lights = new DynamicLightSampler(scene, points, spots);
        Rays = new CpuRayScene(scene.Triangles);
    }

    internal PathScene Scene { get; }
    internal CpuRayScene Rays { get; }
    internal DynamicLightSampler Lights { get; }

    internal DynamicSurface Surface(uint materialId) =>
        _surfaces.TryGetValue(materialId, out var surface) ? surface : new DynamicSurface(materialId);

    internal PathMaterial Material(in RayHit hit) => Scene.Material(Scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex));

    internal Vector3 Shade(in RayHit hit, Vector3 view, uint seed, int samples) =>
        Material(hit).Emission + Lights.Direct(Rays, hit, view, seed, samples);

    public void Dispose() => Rays.Dispose();
}
