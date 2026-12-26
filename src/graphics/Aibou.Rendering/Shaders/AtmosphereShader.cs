using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.AtmosphereHistory;
using static Aibou.Rendering.Shaders.Modules.AtmosphereMedia;
using static Aibou.Rendering.Shaders.Modules.AtmosphereSky;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouAtmosphere", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class AtmosphereShader
{
    internal struct ConstantsData
    {
        public uint Width;
        public uint Height;
        public uint DataIndex;
        public uint DepthIndex;
        public uint ShadowIndex;
        public uint PreviousIndex;
        public uint CurrentIndex;
        public uint HdrIndex;
        public uint Steps;
        public uint VolumeCount;
        public uint ShadowTile;
        public float HistoryWeight;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 4, BindlessIndexField = "Constants.DataIndex")]
    private static GpuStructuredBuffer<Float4> Data;

    [ShaderBinding(1, 1, Space = 1, BindlessIndexField = "Constants.DepthIndex")]
    private static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.ShadowIndex")]
    private static GpuDepthTexture2D Shadows;

    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.PreviousIndex")]
    private static GpuTexture2D<Float4> Previous;

    [ShaderBinding(1, 4, Space = 2, BindlessIndexField = "Constants.CurrentIndex")]
    private static GpuRwTexture2D<Float4> Current;

    [ShaderBinding(1, 5, Space = 2, BindlessIndexField = "Constants.HdrIndex")]
    private static GpuRwTexture2D<Float4> Hdr;

    private static Float4 TransformPoint(Float4 p, uint offset) =>
        new Float4(Dot(p, Data[offset]), Dot(p, Data[offset + 1u]), Dot(p, Data[offset + 2u]), Dot(p, Data[offset + 3u]));

    private static float SunVisibility(Float3 point, float depth)
    {
        Float4 splits = Data[19u];
        if (Constants.ShadowTile == 0u || depth >= splits.w)
        {
            return 1.0f;
        }
        uint cascade = depth < splits.x ? 0u : depth < splits.y ? 1u : depth < splits.z ? 2u : 3u;
        Float4 clip = TransformPoint(new Float4(point, 1.0f), 20u + cascade * 4u);
        Float3 ndc = clip.xyz / Max(Abs(clip.w), 1e-6f);
        if (Abs(ndc.x) >= 1.0f || Abs(ndc.y) >= 1.0f || ndc.z <= 0.0f || ndc.z >= 1.0f)
        {
            return 1.0f;
        }
        Float2 uv = new Float2(0.5f + 0.5f * ndc.x + (float)(cascade & 1u), 0.5f - 0.5f * ndc.y + (float)(cascade >> 1));
        Float2 pixel = uv * (float)Constants.ShadowTile;
        return Shadows.Load(new Int3((int)pixel.x, (int)pixel.y, 0)) + 0.0005f >= ndc.z ? 1.0f : 0.0f;
    }

    private static Float2 BoxRange(Float3 origin, Float3 direction, Float3 center, Float3 halfExtent)
    {
        Float3 reciprocal = (Step(new Float3(0.0f), direction) * 2.0f - new Float3(1.0f)) / Max(Abs(direction), new Float3(1e-8f));
        Float3 a = (center - halfExtent - origin) * reciprocal;
        Float3 b = (center + halfExtent - origin) * reciprocal;
        Float3 near = Min(a, b);
        Float3 far = Max(a, b);
        return new Float2(Max(near.x, Max(near.y, near.z)), Min(far.x, Min(far.y, far.z)));
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    internal static void AtmosphereCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.Width || id.y >= Constants.Height)
        {
            return;
        }
        UInt2 pixel = new UInt2(id.x, id.y);
        Float2 size = new Float2((float)Constants.Width, (float)Constants.Height);
        Float2 uv = (new Float2((float)id.x, (float)id.y) + new Float2(0.5f)) / size;
        Float2 ndc = new Float2(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f);
        Float4 a = TransformPoint(new Float4(ndc, 0.0f, 1.0f), 0u);
        Float4 b = TransformPoint(new Float4(ndc, 0.5f, 1.0f), 0u);
        Float3 start = a.xyz / a.w;
        Float3 ray = Normalize(b.xyz / b.w - start);
        Float4 camera = Data[8u];
        Float4 forward = Data[9u];
        Float3 origin = camera.w > 0.0f ? start - ray * camera.w : camera.xyz;
        float depth = NormalDepth.Load(new Int3((int)id.x, (int)id.y, 0)).w;
        bool sky = depth <= 0.0005f;
        float cosine = Max(Dot(ray, forward.xyz), 0.0001f);
        float distance = sky ? forward.w : Min(forward.w, depth / cosine);
        Float4 sun = Data[10u];
        Float4 air = Data[11u];
        Float4 fog = Data[12u];
        Float4 layer = Data[13u];
        Float4 cloud = Data[14u];
        Float4 wind = Data[16u];
        Float3 direct = Data[15u].xyz;
        Float3 ambient = Data[37u].xyz;
        Float3 scatter = new Float3(0.0f);
        float transmission = 1.0f;
        float mu = Dot(ray, sun.xyz);
        float phaseFog = Phase(mu, air.w);
        float phaseCloud = Phase(mu, 0.75f);
        float jitter = Frac(wind.w + 0.75487766f * (float)id.x + 0.5698403f * (float)id.y);
        bool clouds = layer.w > 0.0f && cloud.y > 0.0f;
        Float2 slab = LayerRange(origin.y - wind.y, ray.y, layer.y, layer.z, distance);
        bool crosses = clouds && slab.y > slab.x;
        bool hasFog = fog.w > 0.0f || Constants.VolumeCount > 0u;
        if (hasFog || crosses)
        {
            // Merge the fog and cloud grids in ray order so overlapping media share one extinction integral.
            uint fogIndex = 1u;
            uint cloudIndex = 0u;
            uint cloudSteps = crosses ? (uint)cloud.w : 0u;
            float t = 0.0f;
            for (uint i = 0u; i < Constants.Steps + cloudSteps + 1u; i++)
            {
                float u = (float)fogIndex / (float)Constants.Steps;
                float fogEnd = hasFog ? distance * u * u : distance;
                float cloudEnd = distance;
                if (crosses && cloudIndex <= cloudSteps)
                {
                    cloudEnd = Lerp(slab.x, slab.y, (float)cloudIndex / cloud.w);
                }
                float end = Min(fogEnd, cloudEnd);
                if (end >= fogEnd)
                {
                    fogIndex++;
                }
                if (end >= cloudEnd)
                {
                    cloudIndex++;
                }
                float sampleT = Lerp(t, end, wind.w < 0.0f ? 0.5f : 0.45f + 0.1f * jitter);
                Float3 p = origin + ray * sampleT;
                float fogTau = fog.w * HeightColumn(origin.y - air.x + ray.y * t,
                    origin.y - air.x + ray.y * end, end - t, layer.x);
                Float3 scatteringTau = fog.xyz * fogTau;
                for (uint j = 0u; j < Constants.VolumeCount; j++)
                {
                    uint offset = 38u + j * 4u;
                    Float4 box = Data[offset];
                    Float4 extent = Data[offset + 1u];
                    Float2 range = BoxRange(origin, ray, box.xyz, extent.xyz);
                    float lo = Max(t, range.x);
                    float hi = Min(end, range.y);
                    if (hi > lo)
                    {
                        Float4 tint = Data[offset + 2u];
                        Float3 local = (origin + ray * (0.5f * (lo + hi)) - box.xyz) / extent.xyz;
                        float tau = box.w * (hi - lo) * VolumeDensity(local, extent.w, tint.w, Data[offset + 3u].x);
                        fogTau += tau;
                        scatteringTau += tint.xyz * tau;
                    }
                }
                float cloudTau = 0.0f;
                if (crosses && sampleT > slab.x && sampleT < slab.y)
                {
                    Float3 q = p - wind.xyz;
                    cloudTau = CloudDensity(q, layer.y, layer.z, layer.w, cloud.x) * cloud.y * (end - t);
                }
                float optical = fogTau + cloudTau;
                if (optical > 0.0f)
                {
                    float tr = Transmittance(optical, 1.0f);
                    Float3 illumination = direct * SunVisibility(p, sampleT * cosine);
                    if (clouds && sun.y > 0.0f)
                    {
                        illumination *= CloudVisibility(p - wind.xyz, sun.xyz, layer, cloud.xy, forward.w, (uint)Data[15u].w);
                    }
                    Float3 source = scatteringTau * (illumination * phaseFog + ambient)
                        + cloudTau * (illumination * phaseCloud + ambient);
                    scatter += source * (transmission * (1.0f - tr) / optical);
                    transmission *= tr;
                }
                t = end;
                if (transmission < 1e-6f || t >= distance || (!hasFog && t >= slab.y))
                {
                    break;
                }
            }
        }
        if (sky)
        {
            scatter += transmission * Radiance(ray, sun.xyz, sun.w, origin.y - air.x, air.y, air.z);
        }
        Float4 water = Data[36u];
        if (water.w > 0.0f && origin.y < air.x)
        {
            float submerged = ray.y > 0.0f ? Min(distance, (air.x - origin.y) / ray.y) : distance;
            float trWater = Transmittance(water.w, submerged);
            scatter = Lerp(water.xyz, scatter, trWater);
            transmission *= trWater;
        }
        Float4 resolved = new Float4(Min(scatter, new Float3(65504.0f)), sky ? 0.0f : Min(depth, 65504.0f));
        if (Constants.HistoryWeight > 0.0f)
        {
            Float3 world = sky ? Data[17u].xyz + ray * distance : origin + ray * (depth / cosine);
            Float2 prev = PreviousUv(world, Data[4u], Data[5u], Data[7u]);
            if (prev.x >= 0.0f && prev.y >= 0.0f && prev.x < 1.0f && prev.y < 1.0f)
            {
                Float4 old = Previous.Load(new Int3((int)(prev.x * size.x), (int)(prev.y * size.y), 0));
                float expected = sky ? 0.0f : Dot(world - Data[17u].xyz, Data[18u].xyz);
                resolved = Resolve(resolved, old, expected, Constants.HistoryWeight, cloud.z);
            }
        }
        Current.Store(pixel, resolved);
        Float4 hdr = Hdr.Load(pixel);
        Float3 color = sky ? resolved.xyz : hdr.xyz * transmission + resolved.xyz;
        Hdr.Store(pixel, new Float4(Clamp(color, new Float3(0.0f), new Float3(65504.0f)), hdr.w));
    }
}
