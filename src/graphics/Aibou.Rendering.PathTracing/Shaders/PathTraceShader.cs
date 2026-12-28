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
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathTraversalModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.PathSamplingModule;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouPathTrace", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class PathTraceShader
{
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
        bool sunShadows = true;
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
                sunShadows = sunTowardAndEnabled.w < 1.5f;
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
            uint pixelDataIndex = Constants.EmitterOffset + Constants.EmitterCount +
                (Constants.PointCount + Constants.SpotCount) * LightStride + pixelIndex * 3u;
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
        Float3 firstAlbedo = new Float3(0.0f);
        Float3 firstWorldNormal = new Float3(0.0f);
        float previousBsdfPdf = 0.0f;
        Float3 firstPosition = new Float3(0.0f);
        Float3 previousPosition = new Float3(0.0f);
        uint firstPrimitive = 0u;
        float firstDepth = 0.0f;
        float firstRoughness = 1.0f;
        uint mediumMaterialOffset = 0u;
        bool cacheableDiffusePath = true;
        bool firstHit = false;
        bool usedScreenTrace = false;
        bool usedOffscreenFallback = false;

        for (uint bounce = 0u; bounce < Constants.MaxBounces; bounce++)
        {
            RayQueryHit hit = TraceFirstVisibleHit(
                rayOrigin, rayDirection, rayMin, rayMax,
                CoverageSeed(seed, bounce, 0u),
                bounce == 0u && Constants.CameraDriven != 0u);
            if (!hit.Hit)
            {
                if (mediumMaterialOffset != 0u)
                {
                    throughput *= Exp(-Data[mediumMaterialOffset + 5u].xyz * rayMax);
                }
                Float3 environmentRadiance = throughput * Constants.Environment.xyz;
                radiance += environmentRadiance;
                if (bounce == 0u)
                {
                    directBounce0 = environmentRadiance;
                }
                break;
            }
            if (mediumMaterialOffset != 0u)
            {
                throughput *= Exp(-Data[mediumMaterialOffset + 5u].xyz * hit.Distance);
            }

            uint triangleOffset = hit.PrimitiveIndex * TriangleStride;
            if (hit.PrimitiveIndex >= Constants.TriangleCount)
            {
                break;
            }

            Float4 aPositionAndFlags = Data[triangleOffset];
            Float3 positionA = aPositionAndFlags.xyz;
            Float3 positionB = Data[triangleOffset + 1u].xyz;
            Float3 positionC = Data[triangleOffset + 2u].xyz;
            Float3 geometricNormal = Normalize(Cross(positionB - positionA, positionC - positionA));
            float baryB = hit.Barycentrics.x;
            float baryC = hit.Barycentrics.y;
            float baryA = 1.0f - baryB - baryC;
            Float3 position = positionA * baryA + positionB * baryB + positionC * baryC;
            Float3 viewDirection = -rayDirection;
            uint surfaceFlags = (uint)aPositionAndFlags.w;
            bool twoSided = (surfaceFlags & TwoSidedFlag) != 0u;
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
            if (bounce == 0u)
            {
                firstPosition = position;
                previousPosition = position;
                if (Constants.CameraDriven != 0u && Constants.PreviousPositionOffset != 0u)
                {
                    uint prior = Constants.PreviousPositionOffset + hit.PrimitiveIndex * 3u;
                    previousPosition = Data[prior].xyz * baryA + Data[prior + 1u].xyz * baryB + Data[prior + 2u].xyz * baryC;
                }
                firstPrimitive = hit.PrimitiveIndex;
                firstDepth = hit.Distance;
                firstHit = true;
            }

            uint materialOffset = MaterialOffset(surfaceFlags);
            Float4 responseData = Data[materialOffset + 2u];
            Float4 textures = Data[materialOffset + 4u];
            Float4 dielectricData = Data[materialOffset + 6u];
            float transmission = dielectricData.x;
            bool exitingMedium = mediumMaterialOffset == materialOffset;
            float etaIncident = mediumMaterialOffset != 0u
                ? Data[mediumMaterialOffset + 6u].y
                : 1.0f;
            float etaTransmitted = exitingMedium ? 1.0f : dielectricData.y;
            uint shading = (uint)responseData.w;
            uint shadingModel = shading & ModelMask;
            if (bounce == 0u && Constants.CameraDriven != 0u && (shading & ApproximateFlag) != 0u)
            {
                // The raster pass evaluated the authored shading. Keep its pixel instead of a stock approximation.
                HistoryColorOutput.Store(outputCoordinate, new Float4(0.0f));
                HistoryGeometryOutput.Store(outputCoordinate, new Float4(0.0f, 0.0f, 0.0f, -1.0f));
                return;
            }

            Float2 surfaceUv = TriangleUv(triangleOffset, hit.Barycentrics);
            Float3 vertexColor = Data[triangleOffset + 6u].xyz * baryA +
                Data[triangleOffset + 7u].xyz * baryB + Data[triangleOffset + 8u].xyz * baryC;
            Float3 baseTexel = textures.x > 0.5f
                ? DecodeAuthoredColor(SampleMaterialTexture(textures.x, surfaceUv).xyz)
                : new Float3(1.0f);
            Float3 baseColor = Data[materialOffset].xyz * baseTexel * vertexColor;
            Float3 emission = Data[materialOffset + 1u].xyz;
            if (textures.w > 0.5f)
            {
                emission *= DecodeAuthoredColor(SampleMaterialTexture(textures.w, surfaceUv).xyz);
            }
            Float4 packedCharacter = Data[materialOffset + 3u];
            float metallic = responseData.x;
            float roughness = responseData.y;
            float rimScale = 1.0f;
            if (textures.z > 0.5f)
            {
                Float4 metalRough = SampleMaterialTexture(textures.z, surfaceUv);
                metallic = Saturate(metallic * metalRough.z);
                roughness = Clamp(roughness * metalRough.y, 0.04f, 1.0f);
                rimScale = metalRough.y;
            }
            if (textures.y > 0.5f)
            {
                Float3 facing = Dot(normal, viewDirection) < 0.0f ? -normal : normal;
                normal = FaceViewer(ApplyNormalMap(
                    facing,
                    normalA + normalB + normalC,
                    Data[triangleOffset + 8u].w,
                    SampleMaterialTexture(textures.y, surfaceUv).xyz,
                    responseData.z), viewDirection);
            }
            if (bounce == 0u)
            {
                firstAlbedo = baseColor;
                firstWorldNormal = normal;
            }
            if (shadingModel == UnlitModel)
            {
                radiance += throughput * (baseColor + emission);
                if (bounce == 0u)
                {
                    directBounce0 = radiance;
                }
                break;
            }
            if (shadingModel == ToonModel)
            {
                metallic = 0.0f;
                roughness = 1.0f;
            }
            cacheableDiffusePath = cacheableDiffusePath &&
                transmission <= 0.0f && metallic <= 0.01f && roughness >= 0.45f && shadingModel != ToonModel;
            bool twoHemispheres = transmission > 0.0f || SheetProbability(packedCharacter, metallic) > 0.0f;
            if (bounce == 0u)
            {
                firstRoughness = roughness;
            }
            // Cache is a terminal diffuse-bounce fallback; glossy paths retain complete BSDF transport.
            else if (bounce > 0u && bounce + 1u == Constants.MaxBounces &&
                cacheableDiffusePath &&
                Constants.AlternateSampling == 0u &&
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
                if (shadingModel == ToonModel)
                {
                    float sunVisibility = 0.0f;
                    if (sunDot > 0.0f && !sunShadows)
                    {
                        sunVisibility = 1.0f;
                    }
                    else if (sunDot > 0.0f)
                    {
                        RayQueryHit toonShadow = TraceFirstVisibleHit(
                            position + normal * 0.0001f, sunToward, 0.0001f, 3.4028234e38f,
                            CoverageSeed(seed, bounce, 1u), false);
                        sunVisibility = toonShadow.Hit ? 0.0f : 1.0f;
                    }
                    Float4 toonData = Data[materialOffset + 6u];
                    Float4 rimData = Data[materialOffset + 7u];
                    radiance += throughput * sunIrradiance * EvaluateToonSun(
                        baseColor,
                        Data[materialOffset + 5u].xyz * baseTexel,
                        rimData.xyz * rimScale,
                        toonData.x,
                        toonData.y,
                        rimData.w,
                        sunDot,
                        Saturate(Dot(normal, viewDirection)),
                        sunVisibility);
                }
                else if (sunCosine > 0.0f)
                {
                    bool sunBlocked = false;
                    if (sunShadows)
                    {
                        RayQueryHit sunShadow = TraceFirstVisibleHit(
                            position + normal * (sunDot < 0.0f ? -0.0001f : 0.0001f),
                            sunToward,
                            0.0001f,
                            3.4028234e38f,
                            CoverageSeed(seed, bounce, 1u),
                            false);
                        sunBlocked = sunShadow.Hit;
                    }
                    if (!sunBlocked)
                    {
                        Float4 sunBsdf = EvaluatePathBsdf(
                            normal, viewDirection, sunToward, baseColor, metallic, roughness,
                            packedCharacter, transmission, etaIncident, etaTransmitted);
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
                uint lightTriangle = (uint)Data[Constants.EmitterOffset + emitterIndex].x;
                uint lightOffset = lightTriangle * TriangleStride;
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
                            bool lightTwoSided = ((uint)lightAFlags.w & TwoSidedFlag) != 0u;
                            float lightCosine = Dot(lightNormal, -lightDirection);
                            lightCosine = lightTwoSided ? Abs(lightCosine) : Max(lightCosine, 0.0f);
                            if (distance > 0.0002f && surfaceCosine > 0.0f && lightCosine > 1e-8f)
                            {
                                RayQueryHit shadowHit = TraceFirstVisibleHit(
                                    position,
                                    lightDirection,
                                    0.0001f,
                                    distance - 0.0001f,
                                    CoverageSeed(seed, bounce, 2u),
                                    false);
                                if (!shadowHit.Hit)
                                {
                                    Float3 lightEmission = EmittedRadiance(lightOffset, new Float2(lightBaryB, lightBaryC));
                                    Float4 bsdf = EvaluatePathBsdf(
                                        normal, viewDirection, lightDirection, baseColor, metallic, roughness,
                                        packedCharacter, transmission, etaIncident, etaTransmitted);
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
                radiance += throughput * (float)Constants.PointCount * SampleLocalLight(
                    Constants.EmitterOffset + Constants.EmitterCount + pointIndex * LightStride,
                    position, normal, viewDirection, baseColor, metallic, roughness, packedCharacter,
                    transmission, etaIncident, etaTransmitted, twoHemispheres,
                    CoverageSeed(seed, bounce, 3u), (uint)Data[materialOffset + 6u].z);
            }

            if (Constants.SpotCount > 0u)
            {
                uint spotIndex = Min(
                    (uint)(Value(seed, bounce * 12u + 4u) * (float)Constants.SpotCount),
                    Constants.SpotCount - 1u);
                radiance += throughput * (float)Constants.SpotCount * SampleLocalLight(
                    Constants.EmitterOffset + Constants.EmitterCount + (Constants.PointCount + spotIndex) * LightStride,
                    position, normal, viewDirection, baseColor, metallic, roughness, packedCharacter,
                    transmission, etaIncident, etaTransmitted, twoHemispheres,
                    CoverageSeed(seed, bounce, 4u), (uint)Data[materialOffset + 6u].z);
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

            if (bounce == 0u)
            {
                directBounce0 = radiance;
            }

            if (bounce + 1u == Constants.MaxBounces)
            {
                break;
            }

            float bsdfSelect = Value(seed, bounce * 12u + 5u);
            float bsdfU = Value(seed, bounce * 12u + 6u);
            float bsdfW = Value(seed, bounce * 12u + 7u);
            Float3 outgoing = SamplePathBsdf(
                normal, viewDirection, baseColor, metallic, roughness, packedCharacter,
                transmission, etaIncident, etaTransmitted, bsdfSelect, bsdfU, bsdfW);
            float outgoingDot = Dot(normal, outgoing);
            float outgoingCosine = twoHemispheres || transmission > 0.0f
                ? Abs(outgoingDot)
                : outgoingDot;
            if (Dot(outgoing, outgoing) <= 1e-8f || outgoingCosine <= 0.0f)
            {
                break;
            }

            Float4 sampledBsdf = EvaluatePathBsdf(
                normal, viewDirection, outgoing, baseColor, metallic, roughness,
                packedCharacter, transmission, etaIncident, etaTransmitted);
            if (sampledBsdf.w <= 1e-8f)
            {
                break;
            }

            throughput *= sampledBsdf.xyz * (outgoingCosine / sampledBsdf.w);
            if (transmission > 0.0f && outgoingDot < 0.0f)
            {
                mediumMaterialOffset = exitingMedium ? 0u : materialOffset;
            }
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
            float capHistory = HistoryLimit(firstPosition, previousPosition, firstDepth, firstRoughness,
                Constants.AlternateSampling != 0u);
            if (Constants.HistoryCount > 0u && !invalidatePreviousHistory)
            {
                Int3 previousLoadCoordinate = new Int3((int)x, (int)y, 0);
                bool reusableHistory = false;
                if (firstHit)
                {
                    Float4 previousClip = Mul(new Float4(previousPosition, 1.0f), previousViewProjection);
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
                            bool sameSurface = Length(previousGeometry.xyz - previousPosition) < Max(0.025f, firstDepth * 0.015f);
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
            StorePathAovs(pixelIndex, firstAlbedo, firstWorldNormal, directBounce0,
                Max(radiance - directBounce0, new Float3(0.0f)), firstHit ? firstDepth : 0.0f);
            return;
        }

        Result.Store(new UInt2(x, y), new Float4(radiance, 1.0f));
        StorePathAovs(pixelIndex, firstAlbedo, firstWorldNormal, directBounce0,
            Max(radiance - directBounce0, new Float3(0.0f)), firstHit ? firstDepth : 0.0f);
    }

    internal static void StorePathAovs(
        uint pixelIndex,
        Float3 albedo,
        Float3 worldNormal,
        Float3 direct,
        Float3 indirect,
        float depth)
    {
        if (ShaderDefines.IsDefined("AIBOU_PATH_AOVS"))
        {
            uint offset = pixelIndex * 5u;
            PathAovOutput[offset] = new Float4(albedo, 0.0f);
            PathAovOutput[offset + 1u] = new Float4(worldNormal, 0.0f);
            PathAovOutput[offset + 2u] = new Float4(direct, 0.0f);
            PathAovOutput[offset + 3u] = new Float4(indirect, 0.0f);
            PathAovOutput[offset + 4u] = new Float4(depth, 0.0f, 0.0f, 0.0f);
        }
    }
}
