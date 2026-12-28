using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

internal sealed class CpuPathIntegrator : IDisposable
{
    private const float SurfaceBias = 0.0001f;
    private readonly PathScene _scene;
    private readonly CoverageRayScene _rays;

    internal CpuPathIntegrator(PathScene scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _rays = new CoverageRayScene(scene);
    }

    internal Vector3 Trace(in RaySegment primary, uint seed, int maxBounces)
        => Trace(primary, seed, maxBounces, 0, 0, 0, out _);

    internal Vector3 Trace(in RaySegment primary, uint seed, int maxBounces, uint lightMaterial,
        uint maskFirst, uint maskLast, out PathLayers layers)
    {
        layers = default;
        ArgumentOutOfRangeException.ThrowIfNegative(maxBounces);

        if (maxBounces == 0)
        {
            return Vector3.Zero;
        }

        Vector3 radiance = Vector3.Zero;
        Vector3 throughput = Vector3.One;
        RaySegment ray = primary;
        bool hasPreviousBsdfSample = false;
        Vector3 previousPosition = default;
        float previousBsdfPdf = 0f;
        PathMaterial? currentMedium = null;

        for (int bounce = 0; bounce < maxBounces; bounce++)
        {
            if (!_rays.Trace(in ray, CoverageSeed(seed, bounce, 0), out RayHit hit))
            {
                if (currentMedium is { } medium)
                {
                    throughput *= BeerLambert(medium.Absorption, ray.MaxDistance);
                }
                Vector3 environment = throughput * _scene.Environment;
                radiance += environment;
                if (bounce == 0)
                {
                    layers.Direct += environment;
                }
                else
                {
                    layers.Indirect += environment;
                }
                break;
            }

            int triangleIndex = _scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex);
            if ((uint)triangleIndex >= (uint)_scene.Triangles.Length)
            {
                break;
            }

            ReadOnlySpan<RayTriangle> triangles = _scene.Triangles;
            ref readonly RayTriangle triangle = ref triangles[triangleIndex];
            PathMaterial material = _scene.Resolve(triangleIndex, hit.TexCoord, hit.Color);
            if (currentMedium is { } active)
            {
                throughput *= BeerLambert(active.Absorption, hit.Distance);
            }
            Vector3 normal = FaceForward(hit.Normal, hit.GeometricNormal, ray.Direction);
            Vector3 view = -ray.Direction;
            Vector3 color = material.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z);
            if (bounce == 0)
            {
                layers.Normal = normal;
                layers.Albedo = material.Model == PathShadingModel.Unlit ? Vector3.Min(material.Emission, Vector3.One) : color;
                layers.Depth = hit.Distance;
                layers.Mask = hit.MaterialId >= maskFirst && hit.MaterialId <= maskLast ? 1 : 0;
            }

            if (IsEmissive(material.Emission) && (hit.FrontFace || triangle.Surface.TwoSided))
            {
                float misWeight = 1f;
                if (hasPreviousBsdfSample && material.Model != PathShadingModel.Unlit &&
                    TryGetLightPdf(previousPosition, hit.Position, triangleIndex, ray.Direction, out float lightPdf))
                {
                    misWeight = PowerHeuristic(previousBsdfPdf, lightPdf);
                }

                Vector3 emitted = throughput * material.Emission * misWeight;
                radiance += emitted;
                if (bounce == 0)
                {
                    layers.Direct += emitted;
                }
                else
                {
                    layers.Indirect += emitted;
                }
                if (material.MaterialId == lightMaterial)
                {
                    layers.LightGroup += emitted;
                }
            }

            if (material.Model == PathShadingModel.Unlit)
            {
                break;
            }
            bool exitingMedium = currentMedium is { } inMedium && inMedium.MaterialId == material.MaterialId;
            float etaIncident = currentMedium?.IndexOfRefraction ?? 1f;
            float etaTransmitted = exitingMedium ? 1f : material.IndexOfRefraction;

            ReadOnlySpan<int> emitters = _scene.Emitters;
            if (emitters.Length > 0)
            {
                float select = Random(seed, bounce, 0);
                float u = Random(seed, bounce, 1);
                float w = Random(seed, bounce, 2);
                AddDirectLight(
                    ref radiance,
                    ref layers.LightGroup,
                    lightMaterial,
                    throughput,
                    in hit,
                    normal,
                    view,
                    color,
                    material,
                    emitters,
                    select,
                    u,
                    w,
                    CoverageSeed(seed, bounce, 1),
                    bounce + 1 == maxBounces,
                    bounce == 0,
                    etaIncident,
                    etaTransmitted,
                    ref layers);
            }

            if (bounce + 1 == maxBounces)
            {
                break;
            }

            float sampleSelect = Random(seed, bounce, 3);
            float sampleU = Random(seed, bounce, 4);
            float sampleW = Random(seed, bounce, 5);
            Float3 sampled = material.Transmission > 0f
                ? PathBsdf.SampleDielectric(ToFloat3(normal), ToFloat3(view), material.Roughness,
                    etaIncident, etaTransmitted, sampleSelect, sampleU, sampleW)
                : CharacterPathBsdf.Sample(ToFloat3(normal), ToFloat3(view), ToFloat3(color),
                    in material, sampleSelect, sampleU, sampleW);
            Vector3 outgoing = new(sampled.x, sampled.y, sampled.z);
            if (!TryNormalize(outgoing, out outgoing))
            {
                break;
            }

            Float4 bsdf = EvaluatePathBsdf(
                ToFloat3(normal),
                ToFloat3(view),
                ToFloat3(outgoing),
                ToFloat3(color),
                in material,
                etaIncident,
                etaTransmitted);
            float cosine = MathF.Abs(Vector3.Dot(normal, outgoing));
            if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w) || cosine <= 0f)
            {
                break;
            }

            Vector3 value = new(bsdf.x, bsdf.y, bsdf.z);
            if (!IsFinite(value))
            {
                break;
            }

            throughput *= value * (cosine / bsdf.w);
            if (!IsFinite(throughput) || throughput == Vector3.Zero)
            {
                break;
            }

            hasPreviousBsdfSample = true;
            previousPosition = hit.Position;
            previousBsdfPdf = bsdf.w;
            if (material.Transmission > 0f && Vector3.Dot(normal, outgoing) < 0f)
            {
                currentMedium = exitingMedium ? null : material;
            }

            ray = new RaySegment(
                hit.Position + normal * MathF.CopySign(SurfaceBias, Vector3.Dot(normal, outgoing)),
                outgoing,
                SurfaceBias,
                float.MaxValue);
        }

        return radiance;
    }

    public void Dispose() => _rays.Dispose();

    private void AddDirectLight(
        ref Vector3 radiance,
        ref Vector3 group,
        uint lightMaterial,
        Vector3 throughput,
        in RayHit hit,
        Vector3 normal,
        Vector3 view,
        Vector3 color,
        PathMaterial material,
        ReadOnlySpan<int> emitters,
        float select,
        float u,
        float w,
        uint coverageSeed,
        bool finalBounce,
        bool primaryBounce,
        float etaIncident,
        float etaTransmitted,
        ref PathLayers layers)
    {
        int emitterSlot = Math.Min((int)(select * emitters.Length), emitters.Length - 1);
        int emitterIndex = emitters[emitterSlot];
        ReadOnlySpan<RayTriangle> triangles = _scene.Triangles;
        if ((uint)emitterIndex >= (uint)triangles.Length)
        {
            return;
        }

        ref readonly RayTriangle emitter = ref triangles[emitterIndex];
        float sqrtU = MathF.Sqrt(u);
        float weightA = 1f - sqrtU;
        float weightB = sqrtU * (1f - w);
        float weightC = sqrtU * w;
        Vector3 emission = _scene.EmittedRadiance(emitterIndex, weightA, weightB, weightC);
        if (!IsEmissive(emission))
        {
            return;
        }

        Vector3 lightPosition =
            (emitter.A.Position * weightA) +
            (emitter.B.Position * weightB) +
            (emitter.C.Position * weightC);
        Vector3 edge1 = emitter.B.Position - emitter.A.Position;
        Vector3 edge2 = emitter.C.Position - emitter.A.Position;
        Vector3 cross = Vector3.Cross(edge1, edge2);
        float twiceArea = cross.Length();
        if (!(twiceArea > 0f) || !float.IsFinite(twiceArea) || !TryNormalize(cross, out Vector3 lightNormal))
        {
            return;
        }

        Vector3 toLight = lightPosition - hit.Position;
        float distanceSquared = toLight.LengthSquared();
        if (!(distanceSquared > 0f) || !float.IsFinite(distanceSquared) ||
            !TryNormalize(toLight, out Vector3 direction))
        {
            return;
        }

        float cosineSurface = Vector3.Dot(normal, direction);
        if (material.Transmission > 0f ||
            material.CharacterSurface?.Kind is Materials.CharacterSurfaceKind.ThinTransmission or Materials.CharacterSurfaceKind.Layered)
        {
            cosineSurface = MathF.Abs(cosineSurface);
        }
        if (cosineSurface <= 0f)
        {
            return;
        }

        float cosineLight = Vector3.Dot(lightNormal, -direction);
        if (emitter.Surface.TwoSided)
        {
            cosineLight = MathF.Abs(cosineLight);
        }

        if (cosineLight <= 0f)
        {
            return;
        }

        Float4 bsdf = EvaluatePathBsdf(
            ToFloat3(normal),
            ToFloat3(view),
            ToFloat3(direction),
            ToFloat3(color),
            in material,
            etaIncident,
            etaTransmitted);
        if (!(bsdf.w > 0f) || !float.IsFinite(bsdf.w))
        {
            return;
        }

        float lightPdf = distanceSquared / (cosineLight * (twiceArea * 0.5f) * emitters.Length);
        if (!(lightPdf > 0f) || !float.IsFinite(lightPdf))
        {
            return;
        }

        float shadowDistance = MathF.Sqrt(distanceSquared);
        if (!(shadowDistance > 2f * SurfaceBias))
        {
            return;
        }

        var shadowRay = new RaySegment(hit.Position, direction, SurfaceBias, shadowDistance - SurfaceBias);
        if (_rays.Occluded(in shadowRay, coverageSeed))
        {
            return;
        }

        float misWeight = finalBounce ? 1f : PowerHeuristic(lightPdf, bsdf.w);
        Vector3 brdf = new(bsdf.x, bsdf.y, bsdf.z);
        Vector3 direct = throughput * emission * brdf * (cosineSurface * misWeight / lightPdf);
        radiance += direct;
        if (primaryBounce)
        {
            layers.Direct += direct;
        }
        else
        {
            layers.Indirect += direct;
        }
        if (emitter.Surface.MaterialId == lightMaterial)
        {
            group += direct;
        }
    }

    private bool TryGetLightPdf(
        Vector3 from,
        Vector3 to,
        int triangleIndex,
        Vector3 incomingDirection,
        out float pdf)
    {
        pdf = 0f;
        ReadOnlySpan<int> emitters = _scene.Emitters;
        if (emitters.Length == 0)
        {
            return false;
        }

        ReadOnlySpan<RayTriangle> triangles = _scene.Triangles;
        if ((uint)triangleIndex >= (uint)triangles.Length)
        {
            return false;
        }

        ref readonly RayTriangle triangle = ref triangles[triangleIndex];
        Vector3 cross = Vector3.Cross(triangle.B.Position - triangle.A.Position, triangle.C.Position - triangle.A.Position);
        float twiceArea = cross.Length();
        if (!(twiceArea > 0f) || !float.IsFinite(twiceArea) || !TryNormalize(cross, out Vector3 geometricNormal))
        {
            return false;
        }

        Vector3 delta = to - from;
        float distanceSquared = delta.LengthSquared();
        float cosine = Vector3.Dot(geometricNormal, -incomingDirection);
        if (triangle.Surface.TwoSided)
        {
            cosine = MathF.Abs(cosine);
        }

        if (!(distanceSquared > 0f) || !float.IsFinite(distanceSquared) || !(cosine > 0f))
        {
            return false;
        }

        pdf = distanceSquared / (cosine * (twiceArea * 0.5f) * emitters.Length);
        return pdf > 0f && float.IsFinite(pdf);
    }

    private static float Random(uint seed, int bounce, int dimension) =>
        PathRandom.Value(seed, (unchecked((uint)bounce * 6u)) + (uint)dimension);

    private static uint CoverageSeed(uint seed, int bounce, uint ray) =>
        PathRandom.Mix(seed ^ (unchecked((uint)bounce * 8u) + ray + 1u));

    private static float PowerHeuristic(float firstPdf, float secondPdf)
    {
        if (!(firstPdf > 0f))
        {
            return 0f;
        }

        if (!(secondPdf > 0f))
        {
            return 1f;
        }

        if (firstPdf <= secondPdf)
        {
            float ratio = firstPdf / secondPdf;
            float square = ratio * ratio;
            return square / (1f + square);
        }

        float inverseRatio = secondPdf / firstPdf;
        return 1f / (1f + (inverseRatio * inverseRatio));
    }

    private static bool IsEmissive(Vector3 emission) =>
        emission.X > 0f || emission.Y > 0f || emission.Z > 0f;

    private static Float4 EvaluatePathBsdf(
        Float3 normal,
        Float3 view,
        Float3 outgoing,
        Float3 color,
        in PathMaterial material,
        float etaIncident,
        float etaTransmitted)
    {
        if (material.Transmission <= 0f)
        {
            return CharacterPathBsdf.Evaluate(normal, view, outgoing, color, in material);
        }

        Float4 dielectric = PathBsdf.EvaluateDielectric(
            normal, view, outgoing, material.Roughness, etaIncident, etaTransmitted);
        float transmission = material.Transmission;
        return new Float4(
            dielectric.x * transmission,
            dielectric.y * transmission,
            dielectric.z * transmission,
            dielectric.w);
    }

    private static Vector3 BeerLambert(Vector3 absorption, float distance)
    {
        static float Attenuation(float coefficient, float pathLength) =>
            coefficient <= 0f ? 1f : MathF.Exp(-coefficient * pathLength);

        return new Vector3(
            Attenuation(absorption.X, distance),
            Attenuation(absorption.Y, distance),
            Attenuation(absorption.Z, distance));
    }

    private static Float3 ToFloat3(Vector3 value) => new(value.X, value.Y, value.Z);

    private static bool TryNormalize(Vector3 value, out Vector3 normalized)
    {
        float lengthSquared = value.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-20f)
        {
            normalized = default;
            return false;
        }

        normalized = value / MathF.Sqrt(lengthSquared);
        return IsFinite(normalized);
    }

    private static Vector3 FaceForward(Vector3 normal, Vector3 geometricNormal, Vector3 incident)
    {
        if (!TryNormalize(normal, out normal))
        {
            normal = TryNormalize(geometricNormal, out Vector3 normalizedGeometric)
                ? normalizedGeometric
                : -incident;
        }

        return Vector3.Dot(normal, incident) > 0f ? -normal : normal;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
