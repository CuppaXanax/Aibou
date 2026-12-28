using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.RaySurfaceModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.ReflectionWeights;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[ShaderDefine("AIBOU_RAY_SURFACE")]
[AibouShader("AibouReflectionTrace", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class HybridReflectionTraceShader
{
    internal struct ConstantsData
    {
        public uint Width, Height, DataIndex, DepthIndex;
        public uint HdrIndex, OutputIndex, ProbeCount, RecordIndex;
        public uint TlasIndex, HasRays, SunShadows;
        public float Thickness, Bias, MinRayWeight;
        public uint Pad1, Pad2;
    }

    [ConstantBuffer]
    [ShaderBinding(3, 2, Register = 0)]
    private static ConstantsData Constants;

    [ShaderBinding(3, 3, Space = 8, BindlessIndexField = "Constants.DataIndex")]
    private static GpuStructuredBuffer<float> Data;

    [ShaderBinding(3, 4, Space = 1, BindlessIndexField = "Constants.DepthIndex")]
    private static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(3, 5, Space = 1, BindlessIndexField = "Constants.HdrIndex")]
    private static GpuTexture2D<Float4> Hdr;

    [ShaderBinding(3, 6, Space = 2, BindlessIndexField = "Constants.OutputIndex")]
    private static GpuRwTexture2D<Float4> Output;

    [IfDefined("AIBOU_RAY_QUERY")]
    [ShaderBinding(3, 7, Space = 9, BindlessIndexField = "Constants.TlasIndex")]
    private static GpuAccelerationStructure SceneTlas;

    private static Float4 DataVector(uint index) => new Float4(
        Data[index * 4u], Data[index * 4u + 1u], Data[index * 4u + 2u], Data[index * 4u + 3u]);

    private static Float4 TransformPoint(Float4 p, uint offset) =>
        new Float4(Dot(p, DataVector(offset)), Dot(p, DataVector(offset + 1u)), Dot(p, DataVector(offset + 2u)), Dot(p, DataVector(offset + 3u)));

    private static Float3 Environment(Float3 position, Float3 direction, float roughness)
    {
        float up = 0.5f + 0.5f * direction.y * (1.0f - roughness);
        Float3 sky = Lerp(DataVector(10u).xyz, DataVector(11u).xyz, up);
        Float3 local = new Float3(0.0f);
        float total = 0.0f;
        for (uint i = 0u; i < Constants.ProbeCount; i++)
        {
            uint index = 12u + 3u * i;
            float influence = ProbeWeight(position, DataVector(index));
            local += Lerp(DataVector(index + 1u).xyz, DataVector(index + 2u).xyz, up) * influence;
            total += influence;
        }
        return Lerp(sky, local / Max(total, 0.0001f), Saturate(total));
    }

    private static Float4 ScreenTrace(Float3 origin, Float3 direction, Float2 size, float roughness)
    {
        Float4 camera = DataVector(8u);
        Float4 forward = DataVector(9u);
        float lo = 0.0f;
        float hi = 0.0f;
        Float4 candidate = new Float4(0.0f);
        // Once a crossing is bracketed, spend the remaining samples refining it.
        int refinements = 0;
        for (int i = 1; i <= 37; i++)
        {
            float fraction = (float)i / 32.0f;
            float t = refinements == 0 ? fraction * fraction * forward.w : (lo + hi) * 0.5f;
            Float3 p = origin + direction * t;
            Float4 clip = TransformPoint(new Float4(p, 1.0f), 4u);
            if (clip.w <= 0.0f || clip.z < 0.0f || clip.z > clip.w)
            {
                break;
            }
            Float2 uv = clip.xy / clip.w * new Float2(0.5f, -0.5f) + new Float2(0.5f);
            if (uv.x < 0.0f || uv.y < 0.0f || uv.x >= 1.0f || uv.y >= 1.0f)
            {
                break;
            }
            Int3 coord = new Int3((int)(uv.x * size.x), (int)(uv.y * size.y), 0);
            Float4 sampleDepth = NormalDepth.Load(coord);
            float delta = Dot(p - camera.xyz, forward.xyz) - sampleDepth.w;
            if (sampleDepth.w > 0.0f && delta >= 0.0f)
            {
                hi = t;
                candidate = new Float4(uv, delta, Dot(sampleDepth.xyz, direction));
            }
            else
            {
                lo = t;
            }
            if (hi > 0.0f)
            {
                if (refinements == 5)
                {
                    break;
                }
                refinements++;
            }
            else if (i == 32)
            {
                break;
            }
        }
        if (candidate.w < -0.01f && hi > Constants.Bias * 2.0f)
        {
            float confidence = ScreenConfidence(candidate.xy, candidate.z / Constants.Thickness, hi / forward.w, roughness);
            Int3 hitCoord = new Int3((int)(candidate.x * size.x), (int)(candidate.y * size.y), 0);
            return new Float4(Hdr.Load(hitCoord).xyz, confidence);
        }
        return new Float4(0.0f);
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    internal static void ReflectionTraceCS([SvDispatchThreadId] UInt3 id)
    {
        if (id.x >= Constants.Width || id.y >= Constants.Height)
        {
            return;
        }
        UInt2 pixel = new UInt2(id.x, id.y);
        Float4 surface = NormalDepth.Load(new Int3((int)id.x, (int)id.y, 0));
        if (surface.w <= 0.0f || Dot(surface.xyz, surface.xyz) < 0.1f)
        {
            Output.Store(pixel, new Float4(0.0f));
            return;
        }
        Float2 size = new Float2((float)Constants.Width, (float)Constants.Height);
        Float2 uv = (new Float2((float)id.x, (float)id.y) + new Float2(0.5f)) / size;
        Float2 ndc = new Float2(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f);
        Float4 a = TransformPoint(new Float4(ndc, 0.0f, 1.0f), 0u);
        Float4 b = TransformPoint(new Float4(ndc, 0.5f, 1.0f), 0u);
        Float3 start = a.xyz / a.w;
        Float3 ray = Normalize(b.xyz / b.w - start);
        Float4 camera = DataVector(8u);
        Float3 eye = camera.w > 0.0f ? start - ray * camera.w : camera.xyz;
        Float3 position = eye + ray * (surface.w / Max(Dot(ray, DataVector(9u).xyz), 0.0001f));
        Float3 normal = Normalize(surface.xyz);
        Float3 direction = Reflect(ray, normal);
        Float3 origin = position + normal * Constants.Bias;
        float roughness = DecodeRoughness(surface.xyz);
        Float4 screen = new Float4(0.0f);
        if (roughness < 0.55f)
        {
            screen = ScreenTrace(origin, direction, size, roughness);
        }

        Float3 fallback = Environment(position, direction, roughness);
        float fresnel = 0.04f + 0.96f * Pow(1.0f - Saturate(Dot(-ray, normal)), 5.0f);
        if (ShaderDefines.IsDefined("AIBOU_RAY_QUERY"))
        {
            float contribution = fresnel * RayConfidence(roughness) * (1.0f - screen.w);
            if (Constants.HasRays != 0u && screen.w < 0.99f && roughness < 0.75f && contribution >= Constants.MinRayWeight)
            {
                Float4 traced = TraceRadiance(SceneTlas, Constants.RecordIndex, origin, direction,
                    Constants.Bias, DataVector(10u).w, surface.w, Constants.SunShadows != 0u);
                float fade = Constants.MinRayWeight > 0.0f ? Saturate((contribution - Constants.MinRayWeight) * 32.0f) : 1.0f;
                fallback = Lerp(fallback, traced.xyz + fallback * traced.w, RayConfidence(roughness) * fade);
            }
        }
        Float3 color = Lerp(fallback, screen.xyz, screen.w);
        Output.Store(pixel, new Float4(Clamp(color, new Float3(0.0f), new Float3(65504.0f)), fresnel));
    }
}
