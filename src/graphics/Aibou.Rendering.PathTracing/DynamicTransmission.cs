using System.Numerics;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Dynamic;

internal static class DynamicTransmission
{
    private const float SurfaceBias = 0.0001f;
    private const float MinimumIndex = 1e-4f;
    private const float MinimumThroughput = 1e-6f;
    private const int MaximumLayers = 32;
    private const int MaximumBranches = 32;

    internal static Vector3 Resolve(
        DynamicWorld world,
        in RayHit hit,
        Vector3 view,
        Vector3 surfaceRadiance,
        uint seed,
        int maxLayers)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLayers);
        if (maxLayers == 0 || !TryNormalize(view, out view))
        {
            return surfaceRadiance;
        }

        int layerLimit = Math.Min(maxLayers, MaximumLayers);
        int mediumStride = layerLimit + 2;
        Span<MediumState> mediumStorage = stackalloc MediumState[MaximumBranches * mediumStride];
        Span<BranchState> pending = stackalloc BranchState[layerLimit + 1];
        mediumStorage[0] = new MediumState(1f, Vector3.Zero, 0u);
        int initialMediumCount = 1;
        MediumState currentMedium = mediumStorage[0];
        DynamicSurface primarySurface = world.Surface(hit.MaterialId);
        if (!hit.FrontFace && IsRefractive(primarySurface.IndexOfRefraction) && !primarySurface.Planar)
        {
            currentMedium = CreateMedium(primarySurface);
            mediumStorage[initialMediumCount++] = currentMedium;
        }

        pending[0] = new BranchState(
            hit.Position,
            -view,
            Vector3.One,
            initialMediumCount,
            layersProcessed: 0,
            hasInitialHit: true,
            initialHit: hit,
            initialRadiance: surfaceRadiance);
        int pendingCount = 1;
        int branchCount = 1;
        Vector3 result = Vector3.Zero;

        while (pendingCount > 0)
        {
            BranchState branch = pending[--pendingCount];
            int mediumBase = branch.MediumSlot * mediumStride;
            int layersProcessed = branch.LayersProcessed;
            bool hasInitialHit = branch.HasInitialHit;
            RayHit currentHit = branch.InitialHit;
            Vector3 localRadiance = branch.InitialRadiance;

            while (layersProcessed < layerLimit && IsVisible(branch.Throughput))
            {
                if (!hasInitialHit)
                {
                    Vector3 rayOrigin = branch.Origin + (branch.Direction * SurfaceBias);
                    var ray = new RaySegment(rayOrigin, branch.Direction, SurfaceBias, float.MaxValue);
                    if (!world.Rays.Trace(in ray, out currentHit))
                    {
                        result += branch.Throughput * world.Scene.Environment;
                        break;
                    }

                    MediumState activeMedium = mediumStorage[mediumBase + branch.MediumCount - 1];
                    if (activeMedium.Absorption != Vector3.Zero)
                    {
                        branch.Throughput *= BeerTransmittance(activeMedium.Absorption, currentHit.Distance);
                        if (!IsVisible(branch.Throughput))
                        {
                            break;
                        }
                    }

                    localRadiance = world.Shade(in currentHit, -branch.Direction, seed, 1);
                }

                hasInitialHit = false;
                layersProcessed++;
                branch.LayersProcessed = layersProcessed;
                branch.HasInitialHit = false;

                DynamicSurface surface = world.Surface(currentHit.MaterialId);
                float opacity = ClampUnit(surface.Opacity);
                result += branch.Throughput * opacity * localRadiance;
                branch.Throughput *= 1f - opacity;
                if (!IsVisible(branch.Throughput))
                {
                    break;
                }

                float surfaceIor = SanitizeIndex(surface.IndexOfRefraction);
                if (!IsRefractive(surfaceIor))
                {
                    branch.Origin = currentHit.Position;
                    continue;
                }

                int activeMediumIndex = mediumBase + branch.MediumCount - 1;
                currentMedium = mediumStorage[activeMediumIndex];
                Vector3 normal = FaceForward(currentHit.Normal, currentHit.GeometricNormal, branch.Direction);
                float incidentIor = currentMedium.IndexOfRefraction;
                float transmittedIor;
                bool entering = currentHit.FrontFace;
                bool matchingExit = !entering
                    && branch.MediumCount > 1
                    && currentMedium.MaterialId == currentHit.MaterialId;
                if (entering)
                {
                    transmittedIor = surfaceIor;
                }
                else
                {
                    transmittedIor = matchingExit
                        ? mediumStorage[activeMediumIndex - 1].IndexOfRefraction
                        : 1f;
                }

                float cosIncident = Math.Clamp(-Vector3.Dot(branch.Direction, normal), 0f, 1f);
                float reflectance;
                Vector3 transmittedDirection;
                if (surface.Planar)
                {
                    reflectance = PlanarReflectance(
                        incidentIor,
                        surfaceIor,
                        cosIncident,
                        out bool totalInternalReflection);
                    if (totalInternalReflection)
                    {
                        reflectance = 1f;
                    }

                    transmittedDirection = branch.Direction;
                }
                else if (!TryRefract(branch.Direction, normal, incidentIor, transmittedIor, out transmittedDirection))
                {
                    reflectance = 1f;
                }
                else
                {
                    reflectance = DielectricReflectance(incidentIor, transmittedIor, cosIncident);
                }

                Vector3 reflectedThroughput = branch.Throughput * reflectance;
                if (IsVisible(reflectedThroughput) && branchCount < MaximumBranches && pendingCount < pending.Length)
                {
                    int reflectedSlot = branchCount++;
                    int reflectedBase = reflectedSlot * mediumStride;
                    Span<MediumState> sourceMedia = mediumStorage.Slice(mediumBase, branch.MediumCount);
                    sourceMedia.CopyTo(mediumStorage.Slice(reflectedBase, branch.MediumCount));
                    Vector3 reflectedDirection = Vector3.Reflect(branch.Direction, normal);
                    if (TryNormalize(reflectedDirection, out reflectedDirection))
                    {
                        pending[pendingCount++] = new BranchState(
                            currentHit.Position,
                            reflectedDirection,
                            reflectedThroughput,
                            branch.MediumCount,
                            layersProcessed,
                            hasInitialHit: false,
                            initialHit: default,
                            initialRadiance: default,
                            mediumSlot: reflectedSlot);
                    }
                    else
                    {
                        result += reflectedThroughput * world.Scene.Environment;
                    }
                }
                else if (IsVisible(reflectedThroughput))
                {
                    result += reflectedThroughput * localRadiance;
                }

                branch.Throughput *= 1f - reflectance;
                if (!IsVisible(branch.Throughput))
                {
                    break;
                }

                if (!surface.Planar)
                {
                    if (entering)
                    {
                        if (branch.MediumCount < mediumStride)
                        {
                            mediumStorage[mediumBase + branch.MediumCount++] = CreateMedium(surface);
                        }
                    }
                    else if (matchingExit && branch.MediumCount > 1)
                    {
                        branch.MediumCount--;
                    }
                }

                branch.Direction = transmittedDirection;
                branch.Origin = currentHit.Position;
            }

            if (layersProcessed >= layerLimit && IsVisible(branch.Throughput))
            {
                result += branch.Throughput * world.Scene.Environment;
            }
        }

        return result;
    }

    private static bool TryRefract(
        Vector3 incident,
        Vector3 normal,
        float incidentIor,
        float transmittedIor,
        out Vector3 refracted)
    {
        float eta = incidentIor / transmittedIor;
        float cosIncident = Math.Clamp(-Vector3.Dot(incident, normal), 0f, 1f);
        float sinTransmittedSquared = eta * eta * MathF.Max(0f, 1f - cosIncident * cosIncident);
        if (sinTransmittedSquared >= 1f)
        {
            refracted = default;
            return false;
        }

        float cosTransmitted = MathF.Sqrt(MathF.Max(0f, 1f - sinTransmittedSquared));
        Vector3 direction = (eta * incident) + ((eta * cosIncident - cosTransmitted) * normal);
        return TryNormalize(direction, out refracted);
    }

    private static float PlanarReflectance(
        float surroundingIor,
        float sheetIor,
        float cosIncident,
        out bool totalInternalReflection)
    {
        float eta = surroundingIor / sheetIor;
        float sinInsideSquared = eta * eta * MathF.Max(0f, 1f - (cosIncident * cosIncident));
        if (sinInsideSquared >= 1f)
        {
            totalInternalReflection = true;
            return 1f;
        }

        totalInternalReflection = false;
        float cosInside = MathF.Sqrt(MathF.Max(0f, 1f - sinInsideSquared));
        float first = DielectricReflectance(surroundingIor, sheetIor, cosIncident);
        float second = DielectricReflectance(sheetIor, surroundingIor, cosInside);
        float denominator = 1f - (first * second);
        return denominator > 0f
            ? Math.Clamp(first + (((1f - first) * (1f - first) * second) / denominator), 0f, 1f)
            : 1f;
    }

    private static float DielectricReflectance(float incidentIor, float transmittedIor, float cosIncident)
    {
        float ratio = (incidentIor - transmittedIor) / (incidentIor + transmittedIor);
        float reflectanceAtNormal = ratio * ratio;
        float grazing = 1f - Math.Clamp(cosIncident, 0f, 1f);
        float grazingSquared = grazing * grazing;
        return reflectanceAtNormal + ((1f - reflectanceAtNormal) * grazingSquared * grazingSquared * grazing);
    }

    private static Vector3 BeerTransmittance(Vector3 absorption, float distance) =>
        new(
            MathF.Exp(-absorption.X * distance),
            MathF.Exp(-absorption.Y * distance),
            MathF.Exp(-absorption.Z * distance));

    private static MediumState CreateMedium(DynamicSurface surface) =>
        new(SanitizeIndex(surface.IndexOfRefraction), SanitizeAbsorption(surface.Absorption), surface.MaterialId);

    private static float SanitizeIndex(float index) =>
        float.IsFinite(index) && index >= MinimumIndex ? index : 1f;

    private static bool IsRefractive(float index) =>
        MathF.Abs(SanitizeIndex(index) - 1f) > 1e-5f;

    private static float ClampUnit(float value) =>
        float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;

    private static Vector3 SanitizeAbsorption(Vector3 value) =>
        new(
            float.IsFinite(value.X) ? MathF.Max(0f, value.X) : 0f,
            float.IsFinite(value.Y) ? MathF.Max(0f, value.Y) : 0f,
            float.IsFinite(value.Z) ? MathF.Max(0f, value.Z) : 0f);

    private static bool IsVisible(Vector3 throughput) =>
        throughput.X > MinimumThroughput || throughput.Y > MinimumThroughput || throughput.Z > MinimumThroughput;

    private static Vector3 FaceForward(Vector3 normal, Vector3 geometricNormal, Vector3 incident)
    {
        if (!TryNormalize(normal, out normal))
        {
            normal = TryNormalize(geometricNormal, out Vector3 normalizedGeometric) ? normalizedGeometric : -incident;
        }

        return Vector3.Dot(normal, incident) > 0f ? -normal : normal;
    }

    private static bool TryNormalize(Vector3 value, out Vector3 normalized)
    {
        float lengthSquared = value.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-20f)
        {
            normalized = default;
            return false;
        }

        normalized = value / MathF.Sqrt(lengthSquared);
        return float.IsFinite(normalized.X) && float.IsFinite(normalized.Y) && float.IsFinite(normalized.Z);
    }

    private readonly record struct MediumState(float IndexOfRefraction, Vector3 Absorption, uint MaterialId);

    private struct BranchState(
        Vector3 origin,
        Vector3 direction,
        Vector3 throughput,
        int mediumCount,
        int layersProcessed,
        bool hasInitialHit,
        RayHit initialHit,
        Vector3 initialRadiance,
        int mediumSlot = 0)
    {
        internal Vector3 Origin = origin;
        internal Vector3 Direction = direction;
        internal Vector3 Throughput = throughput;
        internal int MediumCount = mediumCount;
        internal int LayersProcessed = layersProcessed;
        internal bool HasInitialHit = hasInitialHit;
        internal RayHit InitialHit = initialHit;
        internal Vector3 InitialRadiance = initialRadiance;
        internal int MediumSlot = mediumSlot;
    }
}
