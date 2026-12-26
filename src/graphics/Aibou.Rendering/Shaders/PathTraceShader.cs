using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.Shaders.Modules.PathRandom;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouPathTrace", RequiredFeatures = ShaderFeature.BindlessResources)]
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
        public uint CameraDriven;
        public uint HistoryColorOutputUavIndex;
        public uint HistoryGeometryOutputUavIndex;
        public uint HistoryCount;
        public uint PointCount;
        public uint HistoryColorIndex;
        public uint FrameNumber;
        public uint IsOrthographic;
        public uint NormalDepthIndex;
        public uint SpotCount;
        public uint HistoryGeometryIndex;
        public uint CameraDataIndex;
        public uint AlternateSampling;
        public uint BvhDataIndex;
        public uint BvhNodeCount;
        public uint RadianceCacheReadIndex;
        public uint RadianceCacheStagingIndex;
        public uint Pad0;
        public uint Pad1;
        public uint Pad2;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [IfDefined("AIBOU_RAY_QUERY")]
    [ShaderBinding(1, 0, Space = 9, BindlessIndexField = "Constants.TlasIndex")]
    private static GpuAccelerationStructure SceneTlas;

    [IfDefined("AIBOU_COMPUTE_TRAVERSAL")]
    [ShaderBinding(1, 9, Space = 4, BindlessIndexField = "Constants.BvhDataIndex")]
    private static GpuStructuredBuffer<Float4> BvhNodes;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.ResultIndex")]
    private static GpuRwTexture2D<Float4> Result;

    [ShaderBinding(1, 2, Space = 4, BindlessIndexField = "Constants.DataIndex")]
    private static GpuStructuredBuffer<Float4> Data;

    [ShaderBinding(1, 8, Space = 4, BindlessIndexField = "Constants.CameraDataIndex")]
    private static GpuStructuredBuffer<Float4> CameraData;

    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.HistoryColorIndex")]
    private static GpuTexture2D<Float4> HistoryColor;

    [ShaderBinding(1, 4, Space = 1, BindlessIndexField = "Constants.HistoryGeometryIndex")]
    private static GpuTexture2D<Float4> HistoryGeometry;

    [ShaderBinding(1, 5, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    private static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(1, 6, Space = 2, BindlessIndexField = "Constants.HistoryColorOutputUavIndex")]
    private static GpuRwTexture2D<Float4> HistoryColorOutput;

    [ShaderBinding(1, 7, Space = 2, BindlessIndexField = "Constants.HistoryGeometryOutputUavIndex")]
    private static GpuRwTexture2D<Float4> HistoryGeometryOutput;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuRwStructuredBuffer<uint> RadianceCacheClaims;

    [ShaderBinding(1, 10, Space = 1, BindlessIndexField = "Constants.RadianceCacheReadIndex")]
    private static GpuTexture2D<Float4> RadianceCachePrev;

    [ShaderBinding(1, 11, Space = 2, BindlessIndexField = "Constants.RadianceCacheStagingIndex")]
    private static GpuRwTexture2D<Float4> RadianceCacheStaging;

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
        UInt2 outputCoordinate = new UInt2(x, y);
        bool invalidatePreviousHistory = false;
        if (Constants.CameraDriven != 0u &&
            Constants.AlternateSampling != 0u &&
            Constants.HistoryCount > 0u)
        {
            Float4 previousColor = HistoryColor.Load(new Int3((int)x, (int)y, 0));
            Float4 previousGeometry = HistoryGeometry.Load(new Int3((int)x, (int)y, 0));
            Float4 rasterSurface = NormalDepth.Load(new Int3((int)x, (int)y, 0));
            bool rasterHasSurface = rasterSurface.w > 0.0005f;
            bool historyOccluded = rasterHasSurface && previousColor.w > 0.0f &&
                (previousGeometry.w < 0.0f ||
                 Dot(previousGeometry.xyz - CameraData[4u].xyz, CameraData[5u].xyz) >
                    rasterSurface.w + Max(0.02f, rasterSurface.w * 0.02f));
            invalidatePreviousHistory = historyOccluded;

            uint tileWidth = (Constants.Width + 7u) / 8u;
            uint tileIndex = (x / 8u) + (y / 8u) * tileWidth;
            // Keep refining converged tiles at a lower rate without starving any tile.
            uint refreshMask = previousColor.w >= 32.0f ? 15u : 3u;
            bool sampleThisTile = (tileIndex & refreshMask) == (Constants.FrameNumber & refreshMask);
            if (!sampleThisTile)
            {
                if (previousColor.w > 0.0f && !historyOccluded)
                {
                    HistoryColorOutput.Store(outputCoordinate, previousColor);
                    HistoryGeometryOutput.Store(outputCoordinate, previousGeometry);
                    Result.Store(outputCoordinate, new Float4(previousColor.xyz, 1.0f));
                }
                else
                {
                    HistoryColorOutput.Store(outputCoordinate, new Float4(0.0f));
                    HistoryGeometryOutput.Store(outputCoordinate, new Float4(0.0f, 0.0f, 0.0f, -1.0f));
                }
                return;
            }
        }

        if (Constants.CameraDriven != 0u && Constants.TriangleCount == 0u)
        {
            Float4 rasterSurface = NormalDepth.Load(new Int3((int)x, (int)y, 0));
            if (rasterSurface.w > 0.0005f)
            {
                HistoryColorOutput.Store(outputCoordinate, new Float4(0.0f));
                HistoryGeometryOutput.Store(outputCoordinate, new Float4(0.0f, 0.0f, 0.0f, -1.0f));
                return;
            }

            Float4 environment = new Float4(Constants.Environment.xyz, 1.0f);
            HistoryColorOutput.Store(outputCoordinate, environment);
            HistoryGeometryOutput.Store(outputCoordinate, new Float4(0.0f, 0.0f, 0.0f, -1.0f));
            Result.Store(outputCoordinate, environment);
            return;
        }

        Float3 rayOrigin;
        Float3 rayDirection;
        float rayMin;
        float rayMax;
        uint seed;
        Float3 cameraPosition = new Float3(0.0f);
        Float3 cameraForward = new Float3(0.0f, 0.0f, -1.0f);
        Float4x4 previousViewProjection = new Float4x4(
            new Float4(1.0f, 0.0f, 0.0f, 0.0f),
            new Float4(0.0f, 1.0f, 0.0f, 0.0f),
            new Float4(0.0f, 0.0f, 1.0f, 0.0f),
            new Float4(0.0f, 0.0f, 0.0f, 1.0f));
        Float4x4 currentViewProjection = previousViewProjection;
        Float3 sunToward = new Float3(0.0f);
        Float3 sunIrradiance = new Float3(0.0f);
        bool hasSun = false;
        uint debugMode = 0u;
        if (Constants.CameraDriven != 0u)
        {
            Float4x4 invViewProj = new Float4x4(
                CameraData[0u],
                CameraData[1u],
                CameraData[2u],
                CameraData[3u]);
            Float4 cameraPosAndNear = CameraData[4u];
            Float4 cameraForwardAndFar = CameraData[5u];
            previousViewProjection = new Float4x4(
                CameraData[6u],
                CameraData[7u],
                CameraData[8u],
                CameraData[9u]);
            currentViewProjection = new Float4x4(
                CameraData[10u],
                CameraData[11u],
                CameraData[12u],
                CameraData[13u]);
            Float4 sunTowardAndEnabled = CameraData[14u];
            Float4 sunColorAndDebug = CameraData[15u];
            debugMode = (uint)sunColorAndDebug.w;
            if (sunTowardAndEnabled.w > 0.5f)
            {
                sunToward = Normalize(sunTowardAndEnabled.xyz);
                sunIrradiance = sunColorAndDebug.xyz;
                hasSun = true;
            }
            cameraPosition = cameraPosAndNear.xyz;
            cameraForward = cameraForwardAndFar.xyz;
            Float2 uv = new Float2(
                ((float)x + 0.5f) / (float)Constants.Width,
                ((float)y + 0.5f) / (float)Constants.Height);
            Float2 ndc = new Float2(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f);
            Float4 nearClip = Mul(new Float4(ndc.x, ndc.y, 0.0f, 1.0f), invViewProj);
            Float4 farClip = Mul(new Float4(ndc.x, ndc.y, 1.0f, 1.0f), invViewProj);
            Float3 nearPosition = nearClip.xyz / Max(Abs(nearClip.w), 1e-6f);
            Float3 farPosition = farClip.xyz / Max(Abs(farClip.w), 1e-6f);
            rayDirection = Normalize(farPosition - nearPosition);
            rayOrigin = Constants.IsOrthographic != 0u ? nearPosition : cameraPosAndNear.xyz;
            float depthCosine = Max(Dot(rayDirection, cameraForward), 1e-6f);
            rayMin = Constants.IsOrthographic != 0u ? 0.0f : cameraPosAndNear.w / depthCosine;
            rayMax = Constants.IsOrthographic != 0u
                ? (cameraForwardAndFar.w - cameraPosAndNear.w) / depthCosine
                : cameraForwardAndFar.w / depthCosine;
            seed = Mix((Constants.FrameNumber * 0x9e3779b9u) ^ pixelIndex);
        }
        else
        {
            uint pixelDataIndex = Constants.TriangleCount * 9u + Constants.EmitterCount +
                Constants.PointCount * 2u + pixelIndex * 3u;
            Float4 originAndMin = Data[pixelDataIndex];
            Float4 directionAndMax = Data[pixelDataIndex + 1u];
            Float4 seedAndActive = Data[pixelDataIndex + 2u];
            if (seedAndActive.y == 0.0f)
            {
                return;
            }

            seed = (uint)seedAndActive.x;
            rayOrigin = originAndMin.xyz;
            rayDirection = Normalize(directionAndMax.xyz);
            rayMin = originAndMin.w;
            rayMax = directionAndMax.w;
        }

        Float3 throughput = new Float3(1.0f);
        Float3 radiance = new Float3(0.0f);
        Float3 directBounce0 = new Float3(0.0f);
        float previousBsdfPdf = 0.0f;
        Float3 firstPosition = new Float3(0.0f);
        uint firstPrimitive = 0u;
        float firstDepth = 0.0f;
        float firstRoughness = 1.0f;
        bool firstHit = false;
        bool usedScreenTrace = false;
        bool usedOffscreenFallback = false;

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

            Float4 normalAData = Data[triangleOffset + 3u];
            Float4 normalBData = Data[triangleOffset + 4u];
            Float4 normalCData = Data[triangleOffset + 5u];
            Float3 normalA = normalAData.xyz;
            Float3 normalB = normalBData.xyz;
            Float3 normalC = normalCData.xyz;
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
            if (bounce == 0u)
            {
                firstPosition = position;
                firstPrimitive = hit.PrimitiveIndex;
                firstDepth = hit.Distance;
                firstHit = true;
            }

            Float4 baseColorData = Data[triangleOffset + 6u];
            Float3 baseColor = baseColorData.xyz * Data[triangleOffset + 8u].xyz;
            Float3 emission = Data[triangleOffset + 7u].xyz;
            Float4 packedCharacter = new Float4(
                normalAData.w,
                normalBData.w,
                normalCData.w,
                baseColorData.w);
            float metallic = bPositionAndMetallic.w;
            float roughness = cPositionAndRoughness.w;
            bool twoHemispheres = SheetProbability(packedCharacter, metallic) > 0.0f;
            if (bounce == 0u)
            {
                firstRoughness = roughness;
            }
            // Cached direct light and screen radiance are previews, not full path samples.
            // Accumulate complete paths when the camera is stationary.
            else if (Constants.AlternateSampling == 0u && roughness >= 0.45f &&
                Constants.RadianceCacheReadIndex != InvalidCacheDescriptorIndex)
            {
                uint cacheCascade = SelectCascade(position, cameraPosition);
                uint cacheBase = HashCacheCell(position, normal, cacheCascade);
                uint cacheKeyTag = ComputeCacheKeyTag(position, normal, cacheCascade);
                float cacheNow = (float)(Constants.FrameNumber & 65535u);
                bool cacheHit = false;
                Float3 cachedIndirect = new Float3(0.0f);
                for (uint probe = 0u; probe < ProbeBucketLength; probe++)
                {
                    uint entry = (cacheBase + probe) & CacheEntryMask;
                    UInt2 c0 = CacheSlot0Coord(entry);
                    UInt2 c1 = CacheSlot1Coord(entry);
                    Float4 s0 = RadianceCachePrev.Load(new Int3((int)c0.x, (int)c0.y, 0));
                    Float4 s1 = RadianceCachePrev.Load(new Int3((int)c1.x, (int)c1.y, 0));
                    if (IsCacheEntryCompatible(s0, s1, cacheKeyTag, normal, cacheNow))
                    {
                        cachedIndirect = s0.xyz;
                        cacheHit = true;
                        break;
                    }
                }

                if (cacheHit)
                {
                    radiance += throughput * cachedIndirect;
                    break;
                }
            }

            Float3 bounceStartRadiance = radiance;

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

            if (hasSun)
            {
                float sunDot = Dot(normal, sunToward);
                float sunCosine = twoHemispheres ? Abs(sunDot) : Max(sunDot, 0.0f);
                if (sunCosine > 0.0f)
                {
                    RayQueryHit sunShadow = TraceFirstVisibleHit(
                        position + normal * (sunDot < 0.0f ? -0.0001f : 0.0001f),
                        sunToward,
                        0.0001f,
                        3.4028234e38f);
                    if (!sunShadow.Hit)
                    {
                        Float4 sunBsdf = EvaluateCharacter(normal, viewDirection, sunToward, baseColor, metallic, roughness, packedCharacter);
                        radiance += throughput * sunBsdf.xyz * sunIrradiance * sunCosine;
                    }
                }
            }

            if (Constants.EmitterCount > 0u)
            {
                uint dimension = bounce * 12u;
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
                            float surfaceCosine = twoHemispheres ? Abs(Dot(normal, lightDirection)) : Max(Dot(normal, lightDirection), 0.0f);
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
                                    Float4 bsdf = EvaluateCharacter(normal, viewDirection, lightDirection, baseColor, metallic, roughness, packedCharacter);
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

            if (Constants.PointCount > 0u)
            {
                uint pointIndex = Min(
                    (uint)(Value(seed, bounce * 12u + 3u) * (float)Constants.PointCount),
                    Constants.PointCount - 1u);
                uint pointOffset = (Constants.TriangleCount * 9u + Constants.EmitterCount) + pointIndex * 2u;
                Float4 pointPositionAndRange = Data[pointOffset];
                Float4 pointColorAndIntensity = Data[pointOffset + 1u];
                Float3 toLight = pointPositionAndRange.xyz - position;
                float distanceSquared = Dot(toLight, toLight);
                if (distanceSquared > 1e-8f)
                {
                    float distance = Sqrt(distanceSquared);
                    if (distance > 0.0002f && distance < pointPositionAndRange.w)
                    {
                        Float3 lightDirection = toLight / distance;
                        float surfaceCosine = twoHemispheres ? Abs(Dot(normal, lightDirection)) : Max(Dot(normal, lightDirection), 0.0f);
                        if (surfaceCosine > 0.0f)
                        {
                            RayQueryHit shadowHit = TraceFirstVisibleHit(
                                position, lightDirection, 0.0001f, distance - 0.0001f);
                            if (!shadowHit.Hit)
                            {
                                Float4 bsdf = EvaluateCharacter(normal, viewDirection, lightDirection, baseColor, metallic, roughness, packedCharacter);
                                float rangeFade = Saturate(1.0f - distance / pointPositionAndRange.w);
                                Float3 attenuation = pointColorAndIntensity.xyz *
                                    (pointColorAndIntensity.w * rangeFade * rangeFade / Max(distanceSquared, 0.01f));
                                radiance += throughput * bsdf.xyz * attenuation * surfaceCosine *
                                    (float)Constants.PointCount;
                            }
                        }
                    }
                }
            }

            if (Constants.SpotCount > 0u)
            {
                uint spotIndex = Min(
                    (uint)(Value(seed, bounce * 12u + 4u) * (float)Constants.SpotCount),
                    Constants.SpotCount - 1u);
                uint spotOffset = (Constants.TriangleCount * 9u + Constants.EmitterCount) +
                    Constants.PointCount * 2u + spotIndex * 4u;
                Float4 spotPositionAndRange = Data[spotOffset];
                Float4 spotDirectionAndInner = Data[spotOffset + 1u];
                Float4 spotColorAndIntensity = Data[spotOffset + 2u];
                float outerCosAngle = Data[spotOffset + 3u].x;
                Float3 toLight = spotPositionAndRange.xyz - position;
                float distanceSquared = Dot(toLight, toLight);
                if (distanceSquared > 1e-8f)
                {
                    float distance = Sqrt(distanceSquared);
                    Float3 lightDirection = toLight / distance;
                    float surfaceCosine = twoHemispheres ? Abs(Dot(normal, lightDirection)) : Max(Dot(normal, lightDirection), 0.0f);
                    float coneCosine = Dot(-lightDirection, Normalize(spotDirectionAndInner.xyz));
                    float coneT = Saturate(
                        (coneCosine - outerCosAngle) / Max(spotDirectionAndInner.w - outerCosAngle, 1e-5f));
                    float cone = coneT * coneT * (3.0f - 2.0f * coneT);
                    if (distance < spotPositionAndRange.w && surfaceCosine > 0.0f && cone > 0.0f)
                    {
                        RayQueryHit shadowHit = TraceFirstVisibleHit(
                            position, lightDirection, 0.0001f, distance - 0.0001f);
                        if (!shadowHit.Hit)
                        {
                            Float4 bsdf = EvaluateCharacter(normal, viewDirection, lightDirection, baseColor, metallic, roughness, packedCharacter);
                            float rangeFade = Saturate(1.0f - distance / spotPositionAndRange.w);
                            Float3 attenuation = spotColorAndIntensity.xyz *
                                (spotColorAndIntensity.w * rangeFade * rangeFade * cone /
                                    Max(distanceSquared, 0.01f));
                            radiance += throughput * bsdf.xyz * attenuation * surfaceCosine *
                                (float)Constants.SpotCount;
                        }
                    }
                }
            }

            // Warm the moving-view cache sparsely even while refining a still view.
            if (bounce > 0u && (Constants.AlternateSampling == 0u || (seed & 15u) == 0u) &&
                roughness >= 0.45f &&
                Constants.RadianceCacheStagingIndex != InvalidCacheDescriptorIndex)
            {
                Float3 bounceContribution = Max(radiance - bounceStartRadiance, new Float3(0.0f));
                Float3 invThroughput = new Float3(
                    throughput.x > 1e-4f ? 1.0f / throughput.x : 0.0f,
                    throughput.y > 1e-4f ? 1.0f / throughput.y : 0.0f,
                    throughput.z > 1e-4f ? 1.0f / throughput.z : 0.0f);
                Float3 exitantSample = bounceContribution * invThroughput;
                uint cacheCascade = SelectCascade(position, cameraPosition);
                uint cacheBase = HashCacheCell(position, normal, cacheCascade);
                uint cacheKeyTag = ComputeCacheKeyTag(position, normal, cacheCascade);
                float cacheNow = (float)(Constants.FrameNumber & 65535u);
                for (uint probe = 0u; probe < ProbeBucketLength; probe++)
                {
                    uint entry = (cacheBase + probe) & CacheEntryMask;
                    GpuInterlocked.CompareExchange(ref RadianceCacheClaims[entry], 0u, 1u, out uint previousClaim);
                    if (previousClaim == 0u)
                    {
                        RadianceCacheStaging.Store(CacheSlot0Coord(entry), new Float4(exitantSample, 1.0f));
                        RadianceCacheStaging.Store(CacheSlot1Coord(entry), PackCacheMeta(normal, cacheKeyTag, cacheNow));
                        break;
                    }
                }
            }

            if (bounce + 1u == Constants.MaxBounces)
            {
                break;
            }

            float bsdfSelect = Value(seed, bounce * 12u + 5u);
            float bsdfU = Value(seed, bounce * 12u + 6u);
            float bsdfW = Value(seed, bounce * 12u + 7u);
            Float3 outgoing = SampleCharacter(normal, viewDirection, baseColor, metallic, roughness, packedCharacter, bsdfSelect, bsdfU, bsdfW);
            float outgoingDot = Dot(normal, outgoing);
            float outgoingCosine = twoHemispheres ? Abs(outgoingDot) : outgoingDot;
            if (Dot(outgoing, outgoing) <= 1e-8f || outgoingCosine <= 0.0f)
            {
                break;
            }

            Float4 sampledBsdf = EvaluateCharacter(normal, viewDirection, outgoing, baseColor, metallic, roughness, packedCharacter);
            if (sampledBsdf.w <= 1e-8f)
            {
                break;
            }

            throughput *= sampledBsdf.xyz * (outgoingCosine / sampledBsdf.w);
            previousBsdfPdf = sampledBsdf.w;
            rayOrigin = position + normal * (outgoingDot < 0.0f ? -0.0001f : 0.0001f);
            rayDirection = Normalize(outgoing);
            rayMin = 0.0001f;
            rayMax = 3.4028234e38f;

            // Screen-space trace on bounce 0 for glossy/near-field reflections; falls back to offscreen GPU trace on miss.
            if (bounce == 0u &&
                Constants.CameraDriven != 0u &&
                (Constants.AlternateSampling == 0u || debugMode == 9u) &&
                Constants.HistoryCount > 0u &&
                !invalidatePreviousHistory &&
                roughness <= 0.65f)
            {
                bool screenHit = false;
                Float3 screenRadiance = new Float3(0.0f);
                float marchStep = 0.12f;
                float marchT = 0.08f;
                for (uint s = 0u; s < 8u; s++)
                {
                    Float3 samplePos = rayOrigin + rayDirection * marchT;
                    Float4 sampleClip = Mul(new Float4(samplePos, 1.0f), currentViewProjection);
                    if (sampleClip.w <= 1e-5f)
                    {
                        break;
                    }

                    Float2 sampleNdc = sampleClip.xy / sampleClip.w;
                    Float2 sampleUv = new Float2(sampleNdc.x * 0.5f + 0.5f, 0.5f - sampleNdc.y * 0.5f);
                    if (sampleUv.x < 0.0f || sampleUv.x >= 1.0f || sampleUv.y < 0.0f || sampleUv.y >= 1.0f)
                    {
                        break;
                    }

                    int sx = (int)(sampleUv.x * (float)Constants.Width);
                    int sy = (int)(sampleUv.y * (float)Constants.Height);
                    Int3 sCoord = new Int3(sx, sy, 0);
                    Float4 sNormalDepth = NormalDepth.Load(sCoord);
                    float sampleViewDepth = Dot(samplePos - cameraPosition, cameraForward);
                    float thickness = Max(0.08f, sampleViewDepth * 0.04f);
                    if (sNormalDepth.w > 0.0005f &&
                        sampleViewDepth >= sNormalDepth.w - 0.015f &&
                        sampleViewDepth <= sNormalDepth.w + thickness)
                    {
                        Float4 sGeom = HistoryGeometry.Load(sCoord);
                        Float4 sColor = HistoryColor.Load(sCoord);
                        if (sGeom.w >= 0.0f &&
                            sColor.w > 0.0f &&
                            Length(sGeom.xyz - samplePos) <= Max(0.10f, sampleViewDepth * 0.06f))
                        {
                            screenRadiance = sColor.xyz;
                            screenHit = true;
                            break;
                        }
                    }

                    marchT += marchStep;
                    marchStep *= 1.45f;
                }

                if (screenHit)
                {
                    radiance += throughput * screenRadiance;
                    usedScreenTrace = true;
                    break;
                }
                else
                {
                    usedOffscreenFallback = true;
                }
            }
            if (bounce == 0u)
            {
                directBounce0 = radiance;
            }
        }

        if (Constants.CameraDriven != 0u)
        {
            Float4 rasterSurface = NormalDepth.Load(new Int3((int)x, (int)y, 0));
            bool rasterHasSurface = rasterSurface.w > 0.0005f;
            float tracedViewDepth = Dot(firstPosition - cameraPosition, cameraForward);
            if ((rasterHasSurface && !firstHit) ||
                (rasterHasSurface && firstHit &&
                 tracedViewDepth > rasterSurface.w + Max(0.02f, rasterSurface.w * 0.02f)))
            {
                HistoryColorOutput.Store(outputCoordinate, new Float4(0.0f));
                HistoryGeometryOutput.Store(outputCoordinate, new Float4(0.0f, 0.0f, 0.0f, -1.0f));
                return;
            }

            UInt2 coord = outputCoordinate;
            Float3 resolved = radiance;
            float previousSampleCount = 0.0f;
            float capHistory = Constants.AlternateSampling != 0u
                ? 32.0f : Lerp(8.0f, 32.0f, Saturate(firstRoughness * 2.0f));
            if (Constants.HistoryCount > 0u && !invalidatePreviousHistory)
            {
                Int3 previousLoadCoordinate = new Int3((int)x, (int)y, 0);
                bool reusableHistory = false;
                if (firstHit)
                {
                    Float4 previousClip = Mul(new Float4(firstPosition, 1.0f), previousViewProjection);
                    if (previousClip.w > 1e-6f)
                    {
                        Float2 previousNdc = previousClip.xy / previousClip.w;
                        Float2 previousUv = new Float2(previousNdc.x * 0.5f + 0.5f, 0.5f - previousNdc.y * 0.5f);
                        if (previousUv.x >= 0.0f && previousUv.x < 1.0f &&
                            previousUv.y >= 0.0f && previousUv.y < 1.0f)
                        {
                            int previousX = (int)(previousUv.x * (float)Constants.Width);
                            int previousY = (int)(previousUv.y * (float)Constants.Height);
                            previousLoadCoordinate = new Int3(previousX, previousY, 0);
                            Float4 previousGeometry = HistoryGeometry.Load(previousLoadCoordinate);
                            bool samePrimitive = previousGeometry.w >= 0.0f &&
                                (uint)previousGeometry.w == firstPrimitive;
                            bool sameSurface = Length(previousGeometry.xyz - firstPosition) < Max(0.025f, firstDepth * 0.015f);
                            reusableHistory = samePrimitive && sameSurface;
                        }
                    }
                }
                else if (Constants.AlternateSampling != 0u)
                {
                    Float4 previousGeometry = HistoryGeometry.Load(previousLoadCoordinate);
                    reusableHistory = previousGeometry.w < 0.0f;
                }

                if (reusableHistory)
                {
                    Float4 previousColor = HistoryColor.Load(previousLoadCoordinate);
                    if (previousColor.w > 0.0f)
                    {
                        previousSampleCount = previousColor.w;
                        float currentWeight = 1.0f / Min(previousSampleCount + 1.0f, capHistory);
                        resolved = Lerp(previousColor.xyz, resolved, currentWeight);
                    }
                }
            }

            float nextSampleCount = Min(previousSampleCount + 1.0f, capHistory);
            Float3 outputColor = resolved;
            if (debugMode == 4u || debugMode == 6u || debugMode == 10u)
            {
                outputColor = Max(radiance - directBounce0, new Float3(0.0f));
            }
            else if (debugMode == 7u)
            {
                float specMask = Saturate(1.0f - firstRoughness * 1.5f);
                outputColor = Max(radiance - directBounce0, new Float3(0.0f)) * specMask;
            }
            else if (debugMode == 8u)
            {
                float convergence = Saturate(nextSampleCount / Max(capHistory, 1.0f));
                outputColor = new Float3(1.0f - convergence, convergence, 0.0f);
            }
            else if (debugMode == 9u)
            {
                outputColor = usedScreenTrace
                    ? new Float3(0.0f, 1.0f, 0.0f)
                    : (usedOffscreenFallback ? new Float3(0.0f, 0.25f, 1.0f) : new Float3(0.0f));
            }

            HistoryColorOutput.Store(coord, new Float4(outputColor, nextSampleCount));
            HistoryGeometryOutput.Store(coord, new Float4(
                firstHit ? firstPosition : new Float3(0.0f),
                firstHit ? (float)firstPrimitive : -1.0f));
            Result.Store(coord, new Float4(outputColor, 1.0f));
            return;
        }

        Result.Store(new UInt2(x, y), new Float4(radiance, 1.0f));
    }

    private static RayQueryHit TraceFirstVisibleHit(Float3 origin, Float3 direction, float tMin, float tMax)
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

        if (Constants.TriangleCount == 0u)
        {
            return hit;
        }

        uint nodeIndex = 0u;
        float closestDistance = tMax;
        while (nodeIndex < Constants.BvhNodeCount)
        {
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
                uint triangleOffset = primitiveIndex * 9u;
                Float3 a = Data[triangleOffset].xyz;
                Float3 b = Data[triangleOffset + 1u].xyz;
                Float3 c = Data[triangleOffset + 2u].xyz;
                Float3 edge1 = b - a;
                Float3 edge2 = c - a;
                Float3 p = Cross(direction, edge2);
                float determinant = Dot(edge1, p);
                bool twoSided = Data[triangleOffset].w > 0.5f;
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
                            if (distance >= tMin && distance < closestDistance)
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

    private static bool IntersectsBounds(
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

    private static bool UpdateSlab(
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
