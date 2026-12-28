using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.HybridSampling;
using static Aibou.Rendering.PathTracing.Shaders.Modules.ReflectionWeights;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathLightModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathRandom;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathSurfaceModule;
using static Aibou.Shaders.ShaderMath;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathBindingsModule;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule(RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class PathTraversalModule
{
    internal static RayQueryHit TraceFirstVisibleHit(
        Float3 origin,
        Float3 direction,
        float tMin,
        float tMax,
        uint coverageSeed,
        bool skipBlended)
    {
        RayQueryHit hit = default;
        if (ShaderDefines.IsDefined("AIBOU_RAY_QUERY"))
        {
        float currentMin = tMin;
        for (uint skipped = 0u; skipped <= Constants.TriangleCount; skipped++)
        {
            hit = TraceClosestHitRay(SceneTlas, origin, direction, currentMin, tMax);
            if (!hit.Hit || hit.PrimitiveIndex >= Constants.TriangleCount)
            {
                return hit;
            }

            uint triangleOffset = hit.PrimitiveIndex * TriangleStride;
            Float4 a = Data[triangleOffset];
            uint flags = (uint)a.w;
            bool accepted = (flags & TwoSidedFlag) != 0u;
            if (!accepted)
            {
                Float3 b = Data[triangleOffset + 1u].xyz;
                Float3 c = Data[triangleOffset + 2u].xyz;
                accepted = Dot(direction, Cross(b - a.xyz, c - a.xyz)) <= 0.0f;
            }
            if (accepted && (flags & CoverageFlag) != 0u)
            {
                accepted = IsCovered(triangleOffset, flags, hit.Barycentrics, hit.PrimitiveIndex, coverageSeed, skipBlended);
            }
            if (accepted)
            {
                return hit;
            }

            currentMin = AsFloat(AsUInt(hit.Distance) + 1u);
            if (currentMin >= tMax)
            {
                return default;
            }
        }

        return default;
        }

        if (Constants.TriangleCount == 0u)
        {
            return hit;
        }

        uint nodeIndex = 0u;
        // Bound fallback traversal even if a stale escape link would otherwise cycle.
        uint traversalLimit = Constants.TriangleCount > 0u
            ? Min(Constants.BvhNodeCount, Constants.TriangleCount * 2u - 1u)
            : 0u;
        float closestDistance = tMax;
        for (uint visitedNodes = 0u; visitedNodes < traversalLimit; visitedNodes++)
        {
            if (nodeIndex >= Constants.BvhNodeCount)
            {
                break;
            }

            uint nodeOffset = nodeIndex * 3u;
            Float4 boundsMinAndLeft = BvhNodes[nodeOffset];
            Float4 boundsMax = BvhNodes[nodeOffset + 1u];
            Float4 leaf = BvhNodes[nodeOffset + 2u];
            if (!IntersectsBounds(
                origin, direction, boundsMinAndLeft.xyz, boundsMax.xyz, tMin, closestDistance))
            {
                uint escapeNode = AsUInt(leaf.z);
                nodeIndex = escapeNode > nodeIndex && escapeNode <= Constants.BvhNodeCount
                    ? escapeNode
                    : nodeIndex + 1u;
                continue;
            }

            if (leaf.y > 0.5f)
            {
                uint primitiveIndex = AsUInt(leaf.x);
                uint triangleOffset = primitiveIndex * TriangleStride;
                Float4 aPositionAndFlags = Data[triangleOffset];
                Float3 a = aPositionAndFlags.xyz;
                uint flags = (uint)aPositionAndFlags.w;
                Float3 b = Data[triangleOffset + 1u].xyz;
                Float3 c = Data[triangleOffset + 2u].xyz;
                Float3 edge1 = b - a;
                Float3 edge2 = c - a;
                Float3 p = Cross(direction, edge2);
                float determinant = Dot(edge1, p);
                bool twoSided = (flags & TwoSidedFlag) != 0u;
                if ((twoSided && Abs(determinant) > 1e-8f) ||
                    (!twoSided && determinant > 1e-8f))
                {
                    float inverseDeterminant = 1.0f / determinant;
                    Float3 fromA = origin - a;
                    float baryB = Dot(fromA, p) * inverseDeterminant;
                    if (baryB >= 0.0f && baryB <= 1.0f)
                    {
                        Float3 q = Cross(fromA, edge1);
                        float baryC = Dot(direction, q) * inverseDeterminant;
                        if (baryC >= 0.0f && baryB + baryC <= 1.0f)
                        {
                            float distance = Dot(edge2, q) * inverseDeterminant;
                            if (distance >= tMin && distance < closestDistance &&
                                ((flags & CoverageFlag) == 0u || IsCovered(
                                    triangleOffset, flags, new Float2(baryB, baryC), primitiveIndex, coverageSeed, skipBlended)))
                            {
                                closestDistance = distance;
                                hit.Hit = true;
                                hit.Distance = distance;
                                hit.PrimitiveIndex = primitiveIndex;
                                hit.Barycentrics = new Float2(baryB, baryC);
                            }
                        }
                    }
                }
            }
            nodeIndex++;
        }

        return hit;
    }

    internal static uint CoverageSeed(uint seed, uint bounce, uint ray) => Mix(seed ^ (bounce * 8u + ray + 1u));

    internal static uint MaterialOffset(uint surfaceFlags) =>
        Constants.TriangleCount * TriangleStride + (surfaceFlags >> MaterialIndexShift) * MaterialStride;

    internal static Float4 SampleMaterialTexture(float encodedIndex, Float2 uv) =>
        MaterialTextures[NonUniform((uint)encodedIndex - 1u)].SampleLevel(LinearWrap, uv, 0.0f);

    internal static Float2 TriangleUv(uint triangleOffset, Float2 barycentrics)
    {
        Float2 uvA = new Float2(Data[triangleOffset + 1u].w, Data[triangleOffset + 2u].w);
        Float2 uvB = new Float2(Data[triangleOffset + 3u].w, Data[triangleOffset + 4u].w);
        Float2 uvC = new Float2(Data[triangleOffset + 5u].w, Data[triangleOffset + 6u].w);
        return uvA * (1.0f - barycentrics.x - barycentrics.y) + uvB * barycentrics.x + uvC * barycentrics.y;
    }

    internal static float SurfaceAlpha(uint triangleOffset, uint materialOffset, Float2 barycentrics)
    {
        float alpha = Data[materialOffset].w;
        float baseTexture = Data[materialOffset + 4u].x;
        if (baseTexture > 0.5f)
        {
            alpha *= SampleMaterialTexture(baseTexture, TriangleUv(triangleOffset, barycentrics)).w;
        }
        return alpha;
    }

    internal static bool IsCovered(
        uint triangleOffset, uint flags, Float2 barycentrics, uint primitive, uint coverageSeed, bool skipBlended)
    {
        uint materialOffset = MaterialOffset(flags);
        float cutoff = Data[materialOffset + 1u].w;
        float alpha = SurfaceAlpha(triangleOffset, materialOffset, barycentrics);
        if (cutoff > 0.001f && alpha < cutoff)
        {
            return false;
        }
        if ((flags & BlendFlag) == 0u)
        {
            return true;
        }
        return !skipBlended && CoverageRandom(coverageSeed, primitive) < alpha;
    }

    internal static Float3 EmittedRadiance(uint triangleOffset, Float2 barycentrics)
    {
        uint flags = (uint)Data[triangleOffset].w;
        uint materialOffset = MaterialOffset(flags);
        Float4 emissionAndCutoff = Data[materialOffset + 1u];
        Float3 emission = emissionAndCutoff.xyz;
        float emissiveTexture = Data[materialOffset + 4u].w;
        if (emissiveTexture > 0.5f)
        {
            emission *= DecodeAuthoredColor(SampleMaterialTexture(emissiveTexture, TriangleUv(triangleOffset, barycentrics)).xyz);
        }
        if ((flags & CoverageFlag) == 0u)
        {
            return emission;
        }

        float alpha = SurfaceAlpha(triangleOffset, materialOffset, barycentrics);
        if (emissionAndCutoff.w > 0.001f && alpha < emissionAndCutoff.w)
        {
            return new Float3(0.0f);
        }
        return (flags & BlendFlag) != 0u ? emission * alpha : emission;
    }

    internal static bool IntersectsBounds(
        Float3 origin,
        Float3 direction,
        Float3 boundsMin,
        Float3 boundsMax,
        float tMin,
        float tMax)
    {
        float nearDistance = tMin;
        float farDistance = tMax;
        if (!UpdateSlab(origin.x, direction.x, boundsMin.x, boundsMax.x, ref nearDistance, ref farDistance) ||
            !UpdateSlab(origin.y, direction.y, boundsMin.y, boundsMax.y, ref nearDistance, ref farDistance) ||
            !UpdateSlab(origin.z, direction.z, boundsMin.z, boundsMax.z, ref nearDistance, ref farDistance))
        {
            return false;
        }

        return nearDistance <= farDistance;
    }

    internal static bool UpdateSlab(
        float origin,
        float direction,
        float boundsMin,
        float boundsMax,
        ref float nearDistance,
        ref float farDistance)
    {
        if (Abs(direction) <= 1e-8f)
        {
            return origin >= boundsMin && origin <= boundsMax;
        }

        float inverseDirection = 1.0f / direction;
        float first = (boundsMin - origin) * inverseDirection;
        float second = (boundsMax - origin) * inverseDirection;
        nearDistance = Max(nearDistance, Min(first, second));
        farDistance = Min(farDistance, Max(first, second));
        return nearDistance <= farDistance;
    }
}
