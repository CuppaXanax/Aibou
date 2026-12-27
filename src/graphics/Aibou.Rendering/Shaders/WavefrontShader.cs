using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.HybridSampling;
using static Aibou.Rendering.Shaders.Modules.ReflectionWeights;
using static Aibou.Rendering.Shaders.Modules.Lighting.GpuRadianceCacheModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LightProfileMappingModule;
using static Aibou.Rendering.Shaders.Modules.PathBsdf;
using static Aibou.Rendering.Shaders.Modules.PathLightModule;
using static Aibou.Rendering.Shaders.Modules.PathRandom;
using static Aibou.Rendering.Shaders.Modules.PathSurfaceModule;
using static Aibou.Shaders.ShaderMath;
using static Aibou.Rendering.Shaders.Modules.PathBindingsModule;
using static Aibou.Rendering.Shaders.Modules.PathTraversalModule;
using static Aibou.Rendering.Shaders.Modules.PathSamplingModule;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouWavefront", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class WavefrontShader
{
    // Wavefront permutation: Result is a fixed-slot continuation queue, the two cache
    // bindings hold per-receiver reservoirs, and PreviousPositionOffset selects the wave.
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    internal static void WavefrontCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.Width || id.y >= Constants.Height)
        {
            return;
        }
        UInt2 pixel = new UInt2(id.x, id.y);
        UInt2 directionSlot = new UInt2(id.x + Constants.Width, id.y);
        UInt2 weightSlot = new UInt2(id.x + 2u * Constants.Width, id.y);
        uint wave = Constants.PreviousPositionOffset;
        uint index = id.y * Constants.Width + id.x;
        uint seed = Mix(index ^ (Constants.FrameNumber * 0x9e3779b9u) ^ (wave * 0x85ebca6bu));
        Float4 settings = CameraData[16u];
        Float4 prior = new Float4(0.0f);
        Float4 reservoir = new Float4(0.0f);
        Float4 neighbor = new Float4(0.0f);
        Float3 origin;
        Float3 direction;
        Float3 throughput;
        if (wave == 0u)
        {
            if (Constants.MaxBounces > 1u)
            {
                Result.Store(pixel, new Float4(0.0f));
            }
            Float2 size = new Float2((float)Constants.Width, (float)Constants.Height);
            Float2 gridCenter = new Float2((float)id.x + 0.5f, (float)id.y + 0.5f);
            Float2 raster = Floor(gridCenter * settings.xy / size);
            Int3 address = new Int3((int)raster.x, (int)raster.y, 0);
            Float4 surface = NormalDepth.Load(address);
            HistoryGeometryOutput.Store(pixel, surface);
            if (surface.w <= 0.0005f || Dot(surface.xyz, surface.xyz) < 0.1f || Constants.TriangleCount == 0u)
            {
                HistoryColorOutput.Store(pixel, prior);
                RadianceCacheStaging.Store(pixel, reservoir);
                return;
            }
            Float2 velocity = Motion.Load(address).xy;
            Float2 previous = gridCenter - new Float2(velocity.x, -velocity.y) * size;
            float motionPixels = Length(velocity * size);
            if (Constants.HistoryCount != 0u && previous.x >= 0.0f && previous.y >= 0.0f &&
                previous.x < size.x && previous.y < size.y)
            {
                Int3 coord = new Int3((int)previous.x, (int)previous.y, 0);
                if (SurfaceAgreement(surface, HistoryGeometry.Load(coord)) > 0.8f)
                {
                    prior = HistoryColor.Load(coord);
                    Float3 historyMin = prior.xyz;
                    Float3 historyMax = prior.xyz;
                    for (int historyY = -1; historyY <= 1; historyY++)
                    {
                        for (int historyX = -1; historyX <= 1; historyX++)
                        {
                            int historySampleX = (int)coord.x + historyX;
                            int historySampleY = (int)coord.y + historyY;
                            if (historySampleX < 0 || historySampleY < 0 ||
                                historySampleX >= (int)Constants.Width || historySampleY >= (int)Constants.Height)
                            {
                                continue;
                            }
                            Int3 historyCoord = new Int3(historySampleX, historySampleY, 0);
                            if (SurfaceAgreement(surface, HistoryGeometry.Load(historyCoord)) > 0.8f)
                            {
                                Float3 historyColor = HistoryColor.Load(historyCoord).xyz;
                                historyMin = Min(historyMin, historyColor);
                                historyMax = Max(historyMax, historyColor);
                            }
                        }
                    }
                    Float3 clampMargin = Max((historyMax - historyMin) * 0.1f, new Float3(0.02f));
                    prior = new Float4(Clamp(prior.xyz, historyMin - clampMargin, historyMax + clampMargin), prior.w);
                    reservoir = RadianceCachePrev.Load(coord);
                    if (!RefreshReceiver(index, Constants.FrameNumber, (uint)settings.w, prior.w, motionPixels, reservoir.w))
                    {
                        HistoryColorOutput.Store(pixel, prior);
                        RadianceCacheStaging.Store(pixel, reservoir);
                        return;
                    }
                    if (settings.z >= 4.0f)
                    {
                        int adjacent = (int)previous.x + ((seed & 1u) == 0u ? -1 : 1);
                        Int3 tap = new Int3(adjacent, (int)previous.y, 0);
                        if (adjacent >= 0 && adjacent < (int)Constants.Width && SurfaceAgreement(surface, HistoryGeometry.Load(tap)) > 0.8f)
                        {
                            neighbor = RadianceCachePrev.Load(tap);
                        }
                    }
                }
            }
            Float2 uv = (raster + new Float2(0.5f)) / settings.xy;
            Float2 ndc = new Float2(2.0f * uv.x - 1.0f, 1.0f - 2.0f * uv.y);
            Float4x4 inverse = new Float4x4(CameraData[0u], CameraData[1u], CameraData[2u], CameraData[3u]);
            Float4 nearClip = Mul(new Float4(ndc.x, ndc.y, 0.0f, 1.0f), inverse);
            Float3 nearPoint = nearClip.xyz / Max(nearClip.w, 1e-6f);
            Float3 eye = CameraData[4u].xyz;
            Float3 forward = CameraData[5u].xyz;
            Float3 viewRay = Constants.IsOrthographic != 0u ? forward : Normalize(nearPoint - eye);
            Float3 position = nearPoint + viewRay * ((surface.w - Dot(nearPoint - eye, forward)) / Max(Dot(viewRay, forward), 1e-5f));
            Float3 normal = Normalize(surface.xyz);
            origin = position + normal * Max(0.002f, surface.w * 0.001f);
            direction = DiffuseDirection(normal, Value(seed, 0u), Value(seed, 1u));
            prior = new Float4(prior.xyz, Min(prior.w, motionPixels > 0.5f ? 2.0f : 15.0f));
            throughput = new Float3(1.0f / (prior.w + 1.0f));
            prior = new Float4(prior.xyz * (prior.w / (prior.w + 1.0f)), prior.w + 1.0f);
        }
        else
        {
            Float4 queued = Result.Load(pixel);
            if (queued.w == 0.0f)
            {
                return;
            }
            origin = queued.xyz;
            direction = Result.Load(directionSlot).xyz;
            throughput = Result.Load(weightSlot).xyz;
            prior = HistoryColorOutput.Load(pixel);
            Result.Store(pixel, new Float4(0.0f));
        }

        RayQueryHit hit = TraceFirstVisibleHit(origin, direction, 0.0001f, CameraData[5u].w, seed, false);
        Float3 sample = new Float3(0.0f);
        Float4 selected = new Float4(0.0f);
        bool cacheHit = false;
        if (hit.Hit && hit.PrimitiveIndex < Constants.TriangleCount)
        {
            uint tri = hit.PrimitiveIndex * TriangleStride;
            uint material = MaterialOffset((uint)Data[tri].w);
            Float3 point = origin + direction * hit.Distance;
            Float3 n = Normalize(Cross(Data[tri + 1u].xyz - Data[tri].xyz, Data[tri + 2u].xyz - Data[tri].xyz));
            n = Dot(n, direction) > 0.0f ? -n : n;
            float b = hit.Barycentrics.x;
            float c = hit.Barycentrics.y;
            Float3 baseColor = Data[material].xyz * (Data[tri + 6u].xyz * (1.0f - b - c) + Data[tri + 7u].xyz * b + Data[tri + 8u].xyz * c);
            float texture = Data[material + 4u].x;
            if (texture > 0.5f)
            {
                baseColor *= DecodeAuthoredColor(SampleMaterialTexture(texture, TriangleUv(tri, hit.Barycentrics)).xyz);
            }
            sample = EmittedRadiance(tri, hit.Barycentrics);
            Float4 response = Data[material + 2u];
            if (((uint)response.w & ModelMask) == UnlitModel)
            {
                sample += baseColor;
            }
            else
            {
                uint locals = Constants.PointCount + Constants.SpotCount;
                uint count = locals + (CameraData[14u].w > 0.5f ? 1u : 0u);
                uint offset = Constants.EmitterOffset + Constants.EmitterCount;
                if (count > 0u)
                {
                    for (uint i = 0u; i < (uint)settings.z; i++)
                    {
                        uint light = Min((uint)(Value(seed, i * 2u + 2u) * (float)count), count - 1u);
                        float target = LightTarget(light, locals, offset, point, n);
                        selected = UpdateReservoir(selected, light, target, (float)count, 1.0f, Value(seed, i * 2u + 3u));
                    }
                    if (reservoir.y > 0.0f && (uint)reservoir.x < count)
                    {
                        float target = LightTarget((uint)reservoir.x, locals, offset, point, n);
                        selected = UpdateReservoir(selected, (uint)reservoir.x, target, reservoir.y, Min(reservoir.z, settings.z), Value(seed, 18u));
                    }
                    if (neighbor.y > 0.0f && (uint)neighbor.x < count)
                    {
                        float target = LightTarget((uint)neighbor.x, locals, offset, point, n);
                        selected = UpdateReservoir(selected, (uint)neighbor.x, target, neighbor.y, Min(neighbor.z, settings.z), Value(seed, 21u));
                    }
                    float weight = ReservoirWeight(selected);
                    uint chosen = (uint)selected.x;
                    if (weight > 0.0f && chosen < locals)
                    {
                        sample += weight * SampleLocalLight(offset + chosen * LightStride, point + n * 0.0001f,
                            n, -direction, baseColor, response.x, response.y, Data[material + 3u], false, seed,
                            (uint)Data[material + 6u].z);
                    }
                    else if (weight > 0.0f)
                    {
                        Float3 sun = Normalize(CameraData[14u].xyz);
                        bool visible = true;
                        if (CameraData[14u].w < 1.5f)
                        {
                            RayQueryHit blocker = TraceFirstVisibleHit(point + n * 0.0001f, sun, 0.0001f, 3.4028234e38f, seed, false);
                            visible = !blocker.Hit;
                        }
                        if (visible)
                        {
                            sample += weight * CameraData[15u].xyz * baseColor * (Max(Dot(n, sun), 0.0f) * 0.318309886f);
                        }
                    }
                }
                if (wave > 0u && wave + 1u == Constants.MaxBounces &&
                    response.y >= 0.45f && Constants.WorldRadianceCacheReadIndex != InvalidCacheDescriptorIndex)
                {
                    uint cascade = SelectCascade(point, CameraData[4u].xyz);
                    uint cacheBase = HashCacheCell(point, n, cascade);
                    uint keyTag = ComputeCacheKeyTag(point, n, cascade);
                    float nowFrame = (float)(Constants.FrameNumber & 65535u);
                    for (uint probe = 0u; probe < ProbeBucketLength; probe++)
                    {
                        uint entry = (cacheBase + probe) & CacheEntryMask;
                        UInt2 c0 = CacheSlot0Coord(entry);
                        UInt2 c1 = CacheSlot1Coord(entry);
                        Float4 s0 = WorldRadianceCachePrev.Load(new Int3((int)c0.x, (int)c0.y, 0));
                        Float4 s1 = WorldRadianceCachePrev.Load(new Int3((int)c1.x, (int)c1.y, 0));
                        if (IsCacheEntryCompatible(s0, s1, keyTag, n, nowFrame))
                        {
                            sample = Max(s0.xyz, new Float3(0.0f));
                            cacheHit = true;
                            break;
                        }
                    }
                }
                if (wave > 0u && !cacheHit && Constants.WorldRadianceCacheStagingIndex != InvalidCacheDescriptorIndex &&
                    Dot(sample, sample) > 1e-8f)
                {
                    uint cascade = SelectCascade(point, CameraData[4u].xyz);
                    uint cacheBase = HashCacheCell(point, n, cascade);
                    uint keyTag = ComputeCacheKeyTag(point, n, cascade);
                    float nowFrame = (float)(Constants.FrameNumber & 65535u);
                    for (uint probe = 0u; probe < ProbeBucketLength; probe++)
                    {
                        uint entry = (cacheBase + probe) & CacheEntryMask;
                        GpuInterlocked.CompareExchange(ref RadianceCacheClaims[entry], 0u, 1u, out uint previousClaim);
                        if (previousClaim == 0u)
                        {
                            WorldRadianceCacheStaging.Store(CacheSlot0Coord(entry),
                                new Float4(Clamp(sample, new Float3(0.0f), new Float3(16.0f)), 1.0f));
                            WorldRadianceCacheStaging.Store(CacheSlot1Coord(entry), PackCacheMeta(n, keyTag, nowFrame));
                            break;
                        }
                    }
                }
                Float3 nextWeight = throughput * Saturate(baseColor) * (1.0f - Saturate(response.x));
                if (!cacheHit && wave + 1u < Constants.MaxBounces && Dot(nextWeight, nextWeight) > 0.000001f)
                {
                    Result.Store(pixel, new Float4(point + n * 0.0001f, 1.0f));
                    Result.Store(directionSlot, new Float4(DiffuseDirection(n, Value(seed, 19u), Value(seed, 20u)), 0.0f));
                    Result.Store(weightSlot, new Float4(nextWeight, 0.0f));
                }
            }
        }
        Float3 incoming = Clamp(sample, new Float3(0.0f), new Float3(16.0f));
        if (wave == 0u)
        {
            float error = Length(incoming * throughput - prior.xyz / Max(1.0f, prior.w - 1.0f)) / (0.1f + Length(prior.xyz));
            RadianceCacheStaging.Store(pixel, new Float4(selected.x, Min(ReservoirWeight(selected), 65504.0f), selected.z, error));
        }
        HistoryColorOutput.Store(pixel, new Float4(prior.xyz + throughput * incoming, prior.w));
    }
}
