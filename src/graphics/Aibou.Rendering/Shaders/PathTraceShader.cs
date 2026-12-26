using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Rendering.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.Shaders.Modules.PathLightModule;
using static Aibou.Rendering.Shaders.Modules.PathRandom;
using static Aibou.Rendering.Shaders.Modules.PathSurfaceModule;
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
        public uint EmitterOffset;
        public uint PreviousPositionOffset;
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

    [ShaderBinding(3, 0, Space = 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> MaterialTextures;

    [ShaderBinding(2, 0, Register = 0)]
    private static GpuSampler LinearWrap;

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
        float previousBsdfPdf = 0.0f;
        Float3 firstPosition = new Float3(0.0f);
        Float3 previousPosition = new Float3(0.0f);
        uint firstPrimitive = 0u;
        float firstDepth = 0.0f;
        float firstRoughness = 1.0f;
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
                radiance += throughput * Constants.Environment.xyz;
                break;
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
                radiance += throughput * (float)Constants.PointCount * SampleLocalLight(
                    Constants.EmitterOffset + Constants.EmitterCount + pointIndex * LightStride,
                    position, normal, viewDirection, baseColor, metallic, roughness, packedCharacter, twoHemispheres,
                    CoverageSeed(seed, bounce, 3u), (uint)Data[materialOffset + 6u].z);
            }

            if (Constants.SpotCount > 0u)
            {
                uint spotIndex = Min(
                    (uint)(Value(seed, bounce * 12u + 4u) * (float)Constants.SpotCount),
                    Constants.SpotCount - 1u);
                radiance += throughput * (float)Constants.SpotCount * SampleLocalLight(
                    Constants.EmitterOffset + Constants.EmitterCount + (Constants.PointCount + spotIndex) * LightStride,
                    position, normal, viewDirection, baseColor, metallic, roughness, packedCharacter, twoHemispheres,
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
            if (Constants.PreviousPositionOffset != 0u)
            {
                capHistory = 4.0f;
            }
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
            return;
        }

        Result.Store(new UInt2(x, y), new Float4(radiance, 1.0f));
    }

    private static RayQueryHit TraceFirstVisibleHit(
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

    private static uint CoverageSeed(uint seed, uint bounce, uint ray) => Mix(seed ^ (bounce * 8u + ray + 1u));

    private static uint MaterialOffset(uint surfaceFlags) =>
        Constants.TriangleCount * TriangleStride + (surfaceFlags >> MaterialIndexShift) * MaterialStride;

    private static Float4 SampleMaterialTexture(float encodedIndex, Float2 uv) =>
        MaterialTextures[NonUniform((uint)encodedIndex - 1u)].SampleLevel(LinearWrap, uv, 0.0f);

    private static Float2 TriangleUv(uint triangleOffset, Float2 barycentrics)
    {
        Float2 uvA = new Float2(Data[triangleOffset + 1u].w, Data[triangleOffset + 2u].w);
        Float2 uvB = new Float2(Data[triangleOffset + 3u].w, Data[triangleOffset + 4u].w);
        Float2 uvC = new Float2(Data[triangleOffset + 5u].w, Data[triangleOffset + 6u].w);
        return uvA * (1.0f - barycentrics.x - barycentrics.y) + uvB * barycentrics.x + uvC * barycentrics.y;
    }

    private static float SurfaceAlpha(uint triangleOffset, uint materialOffset, Float2 barycentrics)
    {
        float alpha = Data[materialOffset].w;
        float baseTexture = Data[materialOffset + 4u].x;
        if (baseTexture > 0.5f)
        {
            alpha *= SampleMaterialTexture(baseTexture, TriangleUv(triangleOffset, barycentrics)).w;
        }
        return alpha;
    }

    private static bool IsCovered(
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

    private static Float3 EmittedRadiance(uint triangleOffset, Float2 barycentrics)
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

    private static Float3 SampleLocalLight(
        uint lightOffset,
        Float3 position,
        Float3 normal,
        Float3 viewDirection,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 packedCharacter,
        bool twoHemispheres,
        uint coverageSeed,
        uint objectMask)
    {
        Float4 controls = Data[lightOffset + 4u];
        if (!Reaches((uint)controls.x, objectMask))
        {
            return new Float3(0.0f);
        }

        Float4 positionAndRange = Data[lightOffset];
        Float4 colorAndIntensity = Data[lightOffset + 1u];
        Float4 directionAndType = Data[lightOffset + 2u];
        Float4 shape = Data[lightOffset + 3u];
        Float3 toLight = positionAndRange.xyz - position;
        float distance = Length(toLight);
        if (distance <= 0.0002f)
        {
            return new Float3(0.0f);
        }

        Float3 lightDirection = toLight / distance;
        float cosine = Dot(normal, lightDirection);
        cosine = twoHemispheres ? Abs(cosine) : Max(cosine, 0.0f);
        float attenuation = DistanceAttenuation(directionAndType.w, distance, positionAndRange.w, shape.z);
        if (IsSpot(directionAndType.w))
        {
            attenuation *= Smoothstep(shape.y, shape.x, Dot(-lightDirection, directionAndType.xyz));
            if (controls.y > 0.5f && attenuation > 0.0f)
            {
                Float3 cookie = CookieCoordinates(directionAndType.xyz, shape.y, lightDirection);
                attenuation *= cookie.z > 0.0f ? SampleProfile((uint)controls.y, cookie.xy, false) : 0.0f;
            }
        }
        if (controls.z > 0.5f && attenuation > 0.0f)
        {
            Float2 polar = IesCoordinates(IsSpot(directionAndType.w), directionAndType.xyz, lightDirection);
            attenuation *= SampleProfile((uint)controls.z, polar, true);
        }
        if (cosine * attenuation <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (shape.w > 0.5f)
        {
            RayQueryHit shadowHit = TraceFirstVisibleHit(
                position, lightDirection, 0.0001f, distance - 0.0001f, coverageSeed, false);
            if (shadowHit.Hit)
            {
                return new Float3(0.0f);
            }
        }

        Float4 bsdf = EvaluateCharacter(normal, viewDirection, lightDirection, baseColor, metallic, roughness, packedCharacter);
        return bsdf.xyz * colorAndIntensity.xyz * (colorAndIntensity.w * attenuation * cosine);
    }

    private static float SampleProfile(uint offset, Float2 uv, bool wrapX)
    {
        float x = uv.x * ProfileSize - 0.5f;
        float y = Clamp(uv.y * ProfileSize - 0.5f, 0.0f, ProfileSize - 1.0f);
        x = wrapX ? x : Clamp(x, 0.0f, ProfileSize - 1.0f);
        float x0 = Floor(x);
        float y0 = Floor(y);
        float x1 = wrapX ? (x0 + 1.0f >= ProfileSize ? 0.0f : x0 + 1.0f) : Min(x0 + 1.0f, ProfileSize - 1.0f);
        float y1 = Min(y0 + 1.0f, ProfileSize - 1.0f);
        float left = x0 < 0.0f ? ProfileSize - 1.0f : x0;
        float top = Lerp(ProfileTexel(offset, left, y0), ProfileTexel(offset, x1, y0), x - x0);
        float bottom = Lerp(ProfileTexel(offset, left, y1), ProfileTexel(offset, x1, y1), x - x0);
        return Lerp(top, bottom, y - y0);
    }

    private static float ProfileTexel(uint offset, float x, float y)
    {
        uint index = (uint)(y * ProfileSize + x);
        Float4 texels = Data[offset + (index >> 2)];
        uint lane = index & 3u;
        return lane == 0u ? texels.x : lane == 1u ? texels.y : lane == 2u ? texels.z : texels.w;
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
        uint triangleOffset = triangleIndex * TriangleStride;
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
