using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace Aibou.Rendering.Dynamic;

internal sealed class DynamicWorld : IDisposable
{
    private readonly Dictionary<uint, DynamicSurface> _surfaces = [];
    private CoverageRayScene? _rays;

    internal DynamicWorld(
        PathScene scene,
        PointLight[] points,
        SpotLight[] spots,
        DynamicSurface[]? surfaces = null,
        DirectionalLight? sunLight = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (surfaces is not null)
        {
            ValidateSurfaces(surfaces);
        }

        Scene = scene;
        if (surfaces is not null)
        {
            foreach (var surface in surfaces)
            {
                _surfaces.Add(surface.MaterialId, surface);
            }
        }
        Lights = new DynamicLightSampler(scene, points, spots, sunLight);
    }

    internal static void ValidateSurfaces(ReadOnlySpan<DynamicSurface> surfaces)
    {
        for (int i = 0; i < surfaces.Length; i++)
        {
            DynamicSurface surface = surfaces[i];
            Vector3 absorption = surface.Absorption;
            if (surface.Opacity is not (>= 0f and <= 1f) ||
                !(surface.IndexOfRefraction >= 1f && float.IsFinite(surface.IndexOfRefraction)) ||
                !(absorption.X >= 0f && absorption.Y >= 0f && absorption.Z >= 0f &&
                  float.IsFinite(absorption.X + absorption.Y + absorption.Z)))
            {
                throw new ArgumentOutOfRangeException(nameof(surfaces));
            }

            for (int prior = 0; prior < i; prior++)
            {
                if (surfaces[prior].MaterialId == surface.MaterialId)
                {
                    throw new ArgumentException(
                        $"Surface material {surface.MaterialId} is specified more than once.", nameof(surfaces));
                }
            }
        }
    }

    internal PathScene Scene { get; }
    internal CoverageRayScene Rays => _rays ??= new CoverageRayScene(Scene);
    internal DynamicLightSampler Lights { get; }

    internal DynamicSurface Surface(uint materialId) =>
        _surfaces.TryGetValue(materialId, out var surface) ? surface : new DynamicSurface(materialId);

    /// <summary>Gets the hit's material with its textures sampled.</summary>
    internal PathMaterial Material(in RayHit hit) =>
        Scene.Resolve(Scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex), hit.TexCoord, hit.Color);

    internal Vector3 Shade(in RayHit hit, Vector3 view, uint seed, int samples) =>
        Material(hit).Emission + Lights.Direct(Rays, hit, view, seed, samples);

    public void Dispose()
    {
        _rays?.Dispose();
        _rays = null;
    }
}
