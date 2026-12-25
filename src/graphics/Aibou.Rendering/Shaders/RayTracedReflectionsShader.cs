using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Compute shader that traces inline closest-hit hardware reflection rays against the scene acceleration structure
/// and composites Fresnel-attenuated reflections into HDR color.
/// </summary>
[AibouShader("AibouRayTracedReflections", RequiredFeatures = ShaderFeature.RayTracing | ShaderFeature.BindlessResources)]
internal static partial class RayTracedReflectionsShader
{
    internal struct ConstantsData
    {
        public Float4x4 InvViewProj;
        public Float4 CameraPosAndBias;
        public Float4 CameraForwardAndMaxDist;
        public Float4 SkyZenithAndIntensity;
        public Float4 ToSunAndSunIntensity;
        public uint NormalDepthIndex;
        public uint HdrColorUavIndex;
        public uint TlasSrvIndex;
        public uint Width;
        public uint Height;
        public float NearPlane;
        public uint Pad1;
        public uint IsOrthographic;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    private static GpuTexture2D<Float4> NormalDepthTexture;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.HdrColorUavIndex")]
    private static GpuRwTexture2D<Float4> HdrColorTexture;

    [ShaderBinding(1, 2, Space = 7, BindlessIndexField = "Constants.TlasSrvIndex")]
    private static GpuAccelerationStructure SceneTlas;

    /// <summary>Dispatches per-pixel inline closest-hit reflection queries against the scene acceleration structure.</summary>
    /// <param name="dtid">The dispatch thread coordinate.</param>
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void RayTracedReflectionsCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint px = dtid.x;
        uint py = dtid.y;
        if (px >= Constants.Width || py >= Constants.Height)
        {
            return;
        }

        float intensity = Constants.SkyZenithAndIntensity.w;
        if (intensity <= 0.001f)
        {
            return;
        }

        Float4 normalDepth = NormalDepthTexture.Load(new Int3((int)px, (int)py, 0));
        float viewDepth = normalDepth.w;
        float normalLenSq = Dot(normalDepth.xyz, normalDepth.xyz);
        if (viewDepth <= 0.0005f || normalLenSq <= 1e-5f)
        {
            return;
        }

        Float3 normal = normalDepth.xyz / Sqrt(normalLenSq);
        Float2 uv = new Float2(((float)px + 0.5f) / (float)Constants.Width, ((float)py + 0.5f) / (float)Constants.Height);
        Float2 ndc = new Float2(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f);
        Float4 worldNear = Mul(new Float4(ndc.x, ndc.y, 0.0f, 1.0f), Constants.InvViewProj);
        Float4 worldFar = Mul(new Float4(ndc.x, ndc.y, 1.0f, 1.0f), Constants.InvViewProj);
        Float3 nearPos = worldNear.xyz / (Abs(worldNear.w) > 1e-5f ? worldNear.w : 1.0f);
        Float3 farPos = worldFar.xyz / (Abs(worldFar.w) > 1e-5f ? worldFar.w : 1.0f);

        Float3 camPos = Constants.CameraPosAndBias.xyz;
        Float3 camForward = Constants.CameraForwardAndMaxDist.xyz;
        bool isOrthographic = Constants.IsOrthographic != 0u;
        Float3 viewRay = Normalize(farPos - nearPos);
        float cosAngle = Max(Dot(viewRay, camForward), 0.001f);
        Float3 worldPos = isOrthographic
            ? nearPos + viewRay * (Max(0.0f, viewDepth - Constants.NearPlane) / cosAngle)
            : camPos + viewRay * (viewDepth / cosAngle);

        Float3 viewDir = isOrthographic ? -camForward : Normalize(camPos - worldPos);
        Float3 reflDir = Reflect(-viewDir, normal);
        float nDotV = Saturate(Dot(normal, viewDir));
        float fresnel = 0.04f + 0.96f * Pow(1.0f - nDotV, 5.0f);

        float bias = Constants.CameraPosAndBias.w;
        float maxDist = Constants.CameraForwardAndMaxDist.w;
        Float3 origin = worldPos + normal * bias;

        RayQueryHit hit = TraceClosestHitRay(SceneTlas, origin, reflDir, bias, maxDist);

        Float3 reflColor;
        if (hit.Hit)
        {
            float distFade = 1.0f / (1.0f + hit.Distance * 0.08f);
            float baryShade = 0.65f + 0.35f * Saturate(hit.Barycentrics.x + hit.Barycentrics.y);
            Float3 baseBounce = new Float3(0.45f, 0.48f, 0.52f) * (distFade * baryShade);
            reflColor = baseBounce * Max(Constants.ToSunAndSunIntensity.w * 0.4f, 0.35f);
        }
        else
        {
            float up = Saturate(reflDir.y * 0.5f + 0.5f);
            Float3 horizon = new Float3(0.65f, 0.72f, 0.80f);
            Float3 zenith = Constants.SkyZenithAndIntensity.xyz;
            float sunLobe = Pow(Saturate(Dot(reflDir, Constants.ToSunAndSunIntensity.xyz)), 32.0f) * Constants.ToSunAndSunIntensity.w * 0.35f;
            reflColor = Lerp(horizon, zenith, up) + new Float3(sunLobe, sunLobe * 0.95f, sunLobe * 0.85f);
        }

        UInt2 coord = new UInt2(px, py);
        Float4 hdr = HdrColorTexture.Load(coord);
        float weight = Saturate(fresnel * intensity);
        HdrColorTexture.Store(coord, new Float4(Lerp(hdr.xyz, reflColor, weight), hdr.w));
    }
}
