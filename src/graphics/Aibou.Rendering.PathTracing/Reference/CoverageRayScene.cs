using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;

namespace Aibou.Rendering.Reference;

/// <summary>
/// Traces a path scene on the CPU, treating blended surfaces as stochastic coverage and applying normal maps to hits.
/// </summary>
/// <remarks>
/// A blended hit is kept with a probability equal to its alpha. The decision hashes the ray, so repeated queries agree
/// while jittered samples converge to the blended result.
/// </remarks>
internal sealed class CoverageRayScene : IRayScene
{
    private readonly PathScene _scene;
    private readonly CpuRayScene _rays;

    internal CoverageRayScene(PathScene scene)
    {
        _scene = scene;
        _rays = new CpuRayScene(scene.Triangles);
    }

    public bool Trace(in RaySegment ray, out RayHit hit) => Trace(in ray, 0u, skipBlended: false, out hit);

    /// <summary>Traces with a seed so that repeated identical rays see different coverage decisions.</summary>
    internal bool Trace(in RaySegment ray, uint seed, out RayHit hit) => Trace(in ray, seed, skipBlended: false, out hit);

    /// <summary>Finds the closest opaque or cutout surface, ignoring blended ones that raster draws separately.</summary>
    internal bool TraceOpaque(in RaySegment ray, out RayHit hit) => Trace(in ray, 0u, skipBlended: true, out hit);

    public bool Occluded(in RaySegment ray) => Occluded(in ray, 0u);

    /// <summary>Tests visibility with a seed so that repeated identical rays see different coverage decisions.</summary>
    internal bool Occluded(in RaySegment ray, uint seed) => _scene.HasBlendedSurfaces
        ? TraceCovered(in ray, seed, skipBlended: false, out _, out _)
        : _rays.Occluded(in ray);

    public void Refit(ReadOnlySpan<RayTriangle> triangles) => _rays.Refit(triangles);

    public void Dispose() => _rays.Dispose();

    private bool Trace(in RaySegment ray, uint seed, bool skipBlended, out RayHit hit)
    {
        if (!TraceCovered(in ray, seed, skipBlended, out hit, out int index))
        {
            return false;
        }

        if (_scene.HasNormalMaps)
        {
            hit = hit with
            {
                Normal = PathSurface.MapNormal(in _scene.Triangles[index], _scene.Material(index), hit.Normal, hit.TexCoord, -ray.Direction)
            };
        }
        return true;
    }

    private bool TraceCovered(in RaySegment ray, uint seed, bool skipBlended, out RayHit hit, out int index)
    {
        index = -1;
        if (!_scene.HasBlendedSurfaces && !_scene.HasNormalMaps)
        {
            return _rays.Trace(in ray, out hit);
        }

        seed = Hash(in ray, seed);
        RaySegment remaining = ray;
        while (_rays.Trace(in remaining, out hit))
        {
            index = _scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex);
            if (!_scene.Triangles[index].Surface.Blended ||
                !skipBlended && PathSurfaceModule.CoverageRandom(seed, (uint)index) < hit.Alpha)
            {
                return true;
            }

            float next = MathF.BitIncrement(hit.Distance);
            if (next >= ray.MaxDistance)
            {
                break;
            }
            remaining = remaining with { MinDistance = next };
        }

        hit = default;
        return false;
    }

    private static uint Hash(in RaySegment ray, uint seed)
    {
        uint hash = seed;
        Add(ray.Origin.X);
        Add(ray.Origin.Y);
        Add(ray.Origin.Z);
        Add(ray.Direction.X);
        Add(ray.Direction.Y);
        Add(ray.Direction.Z);
        return hash;

        void Add(float value) => hash = PathRandom.Mix(hash ^ BitConverter.SingleToUInt32Bits(value));
    }
}