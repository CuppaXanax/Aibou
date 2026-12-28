using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.MToonModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.RaySurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Compute shader that traces inline hardware shadow rays against the scene top-level acceleration structure
/// and removes the direct sunlight of occluded surfaces from HDR color.
/// </summary>
/// <remarks>
/// Only sunlight is removed: the receiver is evaluated with its own material, both occluded and with the shadow-map factor
/// that raster lighting already applied, and HDR color changes by the difference.
/// </remarks>
[ShaderDefine("AIBOU_RAY_SURFACE")]
[ShaderDefine("AIBOU_SUNLIGHT_ONLY")]
[AibouShader("AibouRayTracedShadows", RequiredFeatures = ShaderFeature.RayTracing | ShaderFeature.BindlessResources)]
internal static partial class RayTracedShadowsShader
{
    internal struct ConstantsData
    {
        public Float4x4 InvViewProj;
        public Float4 CameraPosAndBias;
        public Float4 CameraForwardAndMaxDist;
        public Float4 ToLight;
        public uint NormalDepthIndex;
        public uint HdrColorUavIndex;
        public uint TlasSrvIndex;
        public uint Width;
        public uint Height;
        public float NearPlane;
        public uint RecordIndex;
        public uint IsOrthographic;
        public uint IndirectColorIndex;
        public uint OpaqueShadowCastersOnly, Pad1, Pad2;
    }

    [ConstantBuffer]
    [ShaderBinding(3, 2, Register = 0)]
    private static ConstantsData Constants;

    [ShaderBinding(3, 3, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    private static GpuTexture2D<Float4> NormalDepthTexture;

    [ShaderBinding(3, 6, Space = 1, BindlessIndexField = "Constants.IndirectColorIndex")]
    private static GpuTexture2D<Float4> IndirectColorTexture;

    [ShaderBinding(3, 4, Space = 2, BindlessIndexField = "Constants.HdrColorUavIndex")]
    private static GpuRwTexture2D<Float4> HdrColorTexture;

    [ShaderBinding(3, 5, Space = 9, BindlessIndexField = "Constants.TlasSrvIndex")]
    private static GpuAccelerationStructure SceneTlas;

    /// <summary>Dispatches per-pixel inline shadow ray queries against the scene acceleration structure.</summary>
    /// <param name="dtid">The dispatch thread coordinate.</param>
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void RayTracedShadowsCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint px = dtid.x;
        uint py = dtid.y;
        if (px >= Constants.Width || py >= Constants.Height)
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
        Float3 toLight = Constants.ToLight.xyz;
        if (Dot(normal, toLight) <= 0.001f)
        {
            return;
        }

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

        float bias = Constants.CameraPosAndBias.w;
        float maxDist = Constants.CameraForwardAndMaxDist.w;
        Float3 origin = worldPos + normal * bias;

        float encodedShadow = IndirectColorTexture.Load(new Int3((int)px, (int)py, 0)).w;
        float rasterShadow = encodedShadow < 0.0f ? Saturate(-encodedShadow - 0.001f) : Saturate(encodedShadow);
        if (rasterShadow <= 0.0f)
        {
            return;
        }
        if (Constants.OpaqueShadowCastersOnly != 0u)
        {
            if (!TraceShadowRay(SceneTlas, origin, toLight, bias, maxDist))
            {
                return;
            }
        }
        else if (TraceVisibility(SceneTlas, Constants.RecordIndex, origin, toLight, bias, maxDist) > 0.0f)
        {
            return;
        }

        // Find the material that raster drew here. Surfaces absent from the ray scene keep their shadow-map result.
        float viewDistance = isOrthographic ? Length(worldPos - nearPos) : viewDepth / cosAngle;
        float tolerance = Max(viewDistance * 0.005f, bias * 2.0f);
        RaySurfaceHit receiver = TraceSurface(SceneTlas, Constants.RecordIndex, isOrthographic ? nearPos : camPos, viewRay,
            Max(viewDistance - tolerance, 0.0f), viewDistance + tolerance, true, out float receiverDistance);
        if (receiver.Visible == 0u || ((receiver.Flags >> ShadingModelShift) & 15u) == 2u)
        {
            return;
        }

        drawConst.DrawFlags |= CameraSurfaceFlag;
        // Keep these as two calls: folded into a loop, the shader compiles but stores nothing on at least one GPU driver.
        ShadeRaySurface(receiver, rasterShadow, out Float3 lit, out Float3 litIndirect);
        ShadeRaySurface(receiver, 0.0f, out Float3 shadowed, out Float3 shadowedIndirect);
        Float3 sunlight = Max(lit - shadowed, new Float3(0.0f)) * (1.0f - RayFog(receiverDistance));
        UInt2 coord = new UInt2(px, py);
        Float4 hdr = HdrColorTexture.Load(coord);
        HdrColorTexture.Store(coord, new Float4(Max(hdr.xyz - sunlight, new Float3(0.0f)), hdr.w));
    }
}
