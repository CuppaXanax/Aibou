using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.Shaders.Modules.PathRandom;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouPathTrace", RequiredFeatures = ShaderFeature.RayTracing | ShaderFeature.BindlessResources)]
internal static partial class PathTraceShader
{
    internal struct ConstantsData
    {
        public uint Width;
        public uint Height;
        public uint TlasIndex;
        public uint ResultIndex;
        public uint DataIndex;
        public uint TriangleCount;
        public uint EmitterCount;
        public uint MaxBounces;
        public Float4 Environment;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 9, BindlessIndexField = "Constants.TlasIndex")]
    private static GpuAccelerationStructure SceneTlas;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.ResultIndex")]
    private static GpuRwTexture2D<Float4> Result;

    [ShaderBinding(1, 2, Space = 4, BindlessIndexField = "Constants.DataIndex")]
    private static GpuStructuredBuffer<Float4> Data;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void PathTraceCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint x = dtid.x;
        uint y = dtid.y;
        if (x >= Constants.Width || y >= Constants.Height)
        {
            return;
        }

        uint pixelIndex = y * Constants.Width + x;
        uint pixelDataIndex = Constants.TriangleCount * 9u + Constants.EmitterCount + pixelIndex * 3u;
        Float4 originAndMin = Data[pixelDataIndex];
        Float4 directionAndMax = Data[pixelDataIndex + 1u];
        Float4 seedAndActive = Data[pixelDataIndex + 2u];
        if (seedAndActive.y == 0.0f)
        {
            return;
        }

        uint seed = (uint)seedAndActive.x;
        Float3 rayOrigin = originAndMin.xyz;
        Float3 rayDirection = Normalize(directionAndMax.xyz);
        float rayMin = originAndMin.w;
        float rayMax = directionAndMax.w;
        Float3 throughput = new Float3(1.0f);
        Float3 radiance = new Float3(0.0f);
        float previousBsdfPdf = 0.0f;

        for (uint bounce = 0u; bounce < Constants.MaxBounces; bounce++)
        {
            RayQueryHit hit = TraceFirstVisibleHit(rayOrigin, rayDirection, rayMin, rayMax);
            if (!hit.Hit)
            {
                radiance += throughput * Constants.Environment.xyz;
                break;
            }

            uint triangleOffset = hit.PrimitiveIndex * 9u;
            if (hit.PrimitiveIndex >= Constants.TriangleCount)
            {
                break;
            }

            Float4 aPositionAndFlags = Data[triangleOffset];
            Float4 bPositionAndMetallic = Data[triangleOffset + 1u];
            Float4 cPositionAndRoughness = Data[triangleOffset + 2u];
            Float3 positionA = aPositionAndFlags.xyz;
            Float3 positionB = bPositionAndMetallic.xyz;
            Float3 positionC = cPositionAndRoughness.xyz;
            Float3 geometricNormal = Normalize(Cross(positionB - positionA, positionC - positionA));
            float baryB = hit.Barycentrics.x;
            float baryC = hit.Barycentrics.y;
            float baryA = 1.0f - baryB - baryC;
            Float3 position = positionA * baryA + positionB * baryB + positionC * baryC;
            Float3 viewDirection = -rayDirection;
            bool twoSided = aPositionAndFlags.w > 0.5f;
            if (twoSided && Dot(geometricNormal, viewDirection) < 0.0f)
            {
                geometricNormal = -geometricNormal;
            }

            Float3 normalA = Data[triangleOffset + 3u].xyz;
            Float3 normalB = Data[triangleOffset + 4u].xyz;
            Float3 normalC = Data[triangleOffset + 5u].xyz;
            Float3 interpolatedNormal = normalA * baryA + normalB * baryB + normalC * baryC;
            float interpolatedNormalLengthSquared = Dot(interpolatedNormal, interpolatedNormal);
            Float3 normal = interpolatedNormalLengthSquared > 1e-8f
                ? interpolatedNormal / Sqrt(interpolatedNormalLengthSquared)
                : geometricNormal;
            if (Dot(normal, geometricNormal) < 0.0f)
            {
                normal = -normal;
            }
            if (twoSided && Dot(normal, viewDirection) < 0.0f)
            {
                normal = -normal;
            }

            Float3 baseColor = Data[triangleOffset + 6u].xyz * Data[triangleOffset + 8u].xyz;
            Float3 emission = Data[triangleOffset + 7u].xyz;
            float metallic = bPositionAndMetallic.w;
            float roughness = cPositionAndRoughness.w;

            if (Max(Max(emission.x, emission.y), emission.z) > 0.0f)
            {
                float emissionWeight = 1.0f;
                if (bounce > 0u)
                {
                    float lightPdf = EmitterPdf(
                        hit.PrimitiveIndex,
                        hit.Distance,
                        geometricNormal,
                        rayDirection,
                        twoSided);
                    emissionWeight = PowerHeuristic(previousBsdfPdf, lightPdf);
                }
                radiance += throughput * emission * emissionWeight;
            }

            if (Constants.EmitterCount > 0u)
            {
                uint dimension = bounce * 6u;
                float selectLight = Value(seed, dimension);
                float sampleU = Value(seed, dimension + 1u);
                float sampleV = Value(seed, dimension + 2u);
                uint emitterIndex = Min((uint)(selectLight * (float)Constants.EmitterCount), Constants.EmitterCount - 1u);
                uint lightTriangle = (uint)Data[Constants.TriangleCount * 9u + emitterIndex].x;
                uint lightOffset = lightTriangle * 9u;
                if (lightTriangle < Constants.TriangleCount)
                {
                    Float4 lightAFlags = Data[lightOffset];
                    Float3 lightA = lightAFlags.xyz;
                    Float3 lightB = Data[lightOffset + 1u].xyz;
                    Float3 lightC = Data[lightOffset + 2u].xyz;
                    Float3 lightNormal = Normalize(Cross(lightB - lightA, lightC - lightA));
                    float lightArea = 0.5f * Length(Cross(lightB - lightA, lightC - lightA));
                    if (lightArea > 1e-8f)
                    {
                        float rootU = Sqrt(sampleU);
                        float lightBaryA = 1.0f - rootU;
                        float lightBaryB = rootU * (1.0f - sampleV);
                        float lightBaryC = rootU * sampleV;
                        Float3 lightPosition = lightA * lightBaryA + lightB * lightBaryB + lightC * lightBaryC;
                        Float3 toLight = lightPosition - position;
                        float distanceSquared = Dot(toLight, toLight);
                        if (distanceSquared > 1e-8f)
                        {
                            float distance = Sqrt(distanceSquared);
                            Float3 lightDirection = toLight / distance;
                            float surfaceCosine = Max(Dot(normal, lightDirection), 0.0f);
                            bool lightTwoSided = lightAFlags.w > 0.5f;
                            float lightCosine = Dot(lightNormal, -lightDirection);
                            lightCosine = lightTwoSided ? Abs(lightCosine) : Max(lightCosine, 0.0f);
                            if (distance > 0.0002f && surfaceCosine > 0.0f && lightCosine > 1e-8f)
                            {
                                RayQueryHit shadowHit = TraceFirstVisibleHit(
                                    position,
                                    lightDirection,
                                    0.0001f,
                                    distance - 0.0001f);
                                if (!shadowHit.Hit)
                                {
                                    Float3 lightEmission = Data[lightOffset + 7u].xyz;
                                    Float4 bsdf = Evaluate(normal, viewDirection, lightDirection, baseColor, metallic, roughness);
                                    float lightPdf = distanceSquared
                                        / (lightCosine * lightArea * (float)Constants.EmitterCount);
                                    float misWeight = bounce + 1u == Constants.MaxBounces
                                        ? 1.0f
                                        : PowerHeuristic(lightPdf, bsdf.w);
                                    Float3 direct = bsdf.xyz * lightEmission
                                        * (surfaceCosine * misWeight / Max(lightPdf, 1e-8f));
                                    radiance += throughput * direct;
                                }
                            }
                        }
                    }
                }
            }

            if (bounce + 1u == Constants.MaxBounces)
            {
                break;
            }

            float bsdfSelect = Value(seed, bounce * 6u + 3u);
            float bsdfU = Value(seed, bounce * 6u + 4u);
            float bsdfW = Value(seed, bounce * 6u + 5u);
            Float3 outgoing = Sample(normal, viewDirection, baseColor, metallic, roughness, bsdfSelect, bsdfU, bsdfW);
            float outgoingCosine = Dot(normal, outgoing);
            if (Dot(outgoing, outgoing) <= 1e-8f || outgoingCosine <= 0.0f)
            {
                break;
            }

            Float4 sampledBsdf = Evaluate(normal, viewDirection, outgoing, baseColor, metallic, roughness);
            if (sampledBsdf.w <= 1e-8f)
            {
                break;
            }

            throughput *= sampledBsdf.xyz * (outgoingCosine / sampledBsdf.w);
            previousBsdfPdf = sampledBsdf.w;
            rayOrigin = position + normal * 0.0001f;
            rayDirection = Normalize(outgoing);
            rayMin = 0.0001f;
            rayMax = 3.4028234e38f;
        }

        Result.Store(new UInt2(x, y), new Float4(radiance, 1.0f));
    }

    private static RayQueryHit TraceFirstVisibleHit(Float3 origin, Float3 direction, float tMin, float tMax)
    {
        RayQueryHit hit = default;
        float currentMin = tMin;
        for (uint skipped = 0u; skipped <= Constants.TriangleCount; skipped++)
        {
            hit = TraceClosestHitRay(SceneTlas, origin, direction, currentMin, tMax);
            if (!hit.Hit || hit.PrimitiveIndex >= Constants.TriangleCount)
            {
                return hit;
            }

            uint triangleOffset = hit.PrimitiveIndex * 9u;
            Float4 a = Data[triangleOffset];
            if (a.w > 0.5f)
            {
                return hit;
            }

            Float3 b = Data[triangleOffset + 1u].xyz;
            Float3 c = Data[triangleOffset + 2u].xyz;
            Float3 geometricNormal = Cross(b - a.xyz, c - a.xyz);
            if (Dot(direction, geometricNormal) <= 0.0f)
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

    private static float EmitterPdf(uint triangleIndex, float distance, Float3 geometricNormal, Float3 rayDirection, bool twoSided)
    {
        uint triangleOffset = triangleIndex * 9u;
        Float3 a = Data[triangleOffset].xyz;
        Float3 b = Data[triangleOffset + 1u].xyz;
        Float3 c = Data[triangleOffset + 2u].xyz;
        float area = 0.5f * Length(Cross(b - a, c - a));
        float cosine = Dot(geometricNormal, -rayDirection);
        cosine = twoSided ? Abs(cosine) : Max(cosine, 0.0f);
        if (Constants.EmitterCount > 0u && area > 1e-8f && cosine > 1e-8f)
        {
            return distance * distance / (cosine * area * (float)Constants.EmitterCount);
        }

        return 0.0f;
    }

    private static float PowerHeuristic(float pdfA, float pdfB)
    {
        if (pdfA <= 0.0f)
        {
            return 0.0f;
        }
        float ratio = pdfB / pdfA;
        return 1.0f / (1.0f + ratio * ratio);
    }
}
