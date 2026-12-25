using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Screen-space reflections using linear view-space raymarching with binary refinement,
/// thickness rejection, screen-edge fade, and Schlick Fresnel energy-preserving blending.
/// </summary>
[AibouShader("AibouSsr", LogicalPath = "Passes/Ssr")]
internal static partial class SsrShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static SsrConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 7, BindlessIndexField = "Constants.DepthTextureIndex")]
    private static GpuTexture2D<Float4> NormalDepthTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderBinding(1, 2, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    /// <summary>Generates a full-screen triangle.</summary>
    /// <param name="vertexId">The vertex index.</param>
    /// <returns>Clip-space position and UV.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut SsrVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    /// <summary>Raymarches screen-space reflections and blends them into HDR color.</summary>
    /// <param name="input">Full-screen interpolants.</param>
    /// <returns>HDR color with screen-space reflections composited.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SsrPS(VSOut input)
    {
        Float3 baseColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, input.UV, 0.0f).xyz);
        if (Constants.Intensity <= 0.001f || Constants.MaxDistance <= 0.01f)
        {
            return new Float4(baseColor, 1.0f);
        }

        Float4 normalDepth = NormalDepthTexture.SampleLevel(PointClamp, input.UV, 0.0f);
        float linearDepth = normalDepth.w;
        float normalLenSq = Dot(normalDepth.xyz, normalDepth.xyz);
        if (linearDepth <= 0.0001f || normalLenSq <= 1e-5f)
        {
            return new Float4(baseColor, 1.0f);
        }

        Float3 worldNormal = normalDepth.xyz / Sqrt(normalLenSq);
        Float3 viewNormal = Normalize(new Float3(
            Dot(worldNormal, Constants.ViewCol0ProjX.xyz),
            Dot(worldNormal, Constants.ViewCol1ProjY.xyz),
            Dot(worldNormal, Constants.ViewCol2Far.xyz)));

        float projM11 = Max(Abs(Constants.ViewCol0ProjX.w), 1e-4f);
        float projM22 = Max(Abs(Constants.ViewCol1ProjY.w), 1e-4f);
        bool isOrthographic = Constants.IsOrthographic > 0.5f;

        Float2 ndc = new Float2(input.UV.x * 2.0f - 1.0f, 1.0f - input.UV.y * 2.0f);
        float viewScale = isOrthographic ? 1.0f : linearDepth;
        float projectionOffsetSign = isOrthographic ? -1.0f : 1.0f;
        Float3 viewPos = new Float3(
            (ndc.x + Constants.ProjectionOffsetX * projectionOffsetSign) * viewScale / projM11,
            (ndc.y + Constants.ProjectionOffsetY * projectionOffsetSign) * viewScale / projM22,
            -linearDepth);

        Float3 viewDir = isOrthographic ? new Float3(0.0f, 0.0f, -1.0f) : Normalize(viewPos);
        Float3 reflDir = Reflect(viewDir, viewNormal);

        // Reject reflections pointing strongly back toward the camera.
        if (reflDir.z > 0.35f)
        {
            return new Float4(baseColor, 1.0f);
        }

        float maxDist = Constants.MaxDistance;
        Float3 rayOrigin = viewPos + viewNormal * (0.04f + linearDepth * 0.008f);

        bool hit = false;
        Float2 hitUv = input.UV;
        float hitT = 0.0f;
        float prevT = 0.0f;

        // Progressive quadratic step spacing gives crisp near-field contact reflections
        // while still covering full MaxDistance; refine any depth crossing BEFORE thickness rejection.
        for (int step = 1; step <= 24; step++)
        {
            float frac = (float)step * (1.0f / 24.0f);
            float t = maxDist * (frac * frac);
            Float3 samplePos = rayOrigin + reflDir * t;
            float rayDepth = -samplePos.z;
            if (rayDepth <= 0.05f || rayDepth > Constants.ViewCol2Far.w)
            {
                break;
            }

            Float2 sampleUv = ProjectViewPositionToUv(
                samplePos, rayDepth, projM11, projM22,
                Constants.ProjectionOffsetX, Constants.ProjectionOffsetY, isOrthographic);

            if (sampleUv.x < 0.0f || sampleUv.x > 1.0f || sampleUv.y < 0.0f || sampleUv.y > 1.0f)
            {
                break;
            }

            float sceneDepth = NormalDepthTexture.SampleLevel(PointClamp, sampleUv, 0.0f).w;
            if (sceneDepth > 0.0001f && rayDepth > sceneDepth)
            {
                // Binary refinement between previous miss and current crossing.
                float lo = prevT;
                float hi = t;
                Float2 refinedUv = sampleUv;
                float refinedRayDepth = rayDepth;
                float refinedSceneDepth = sceneDepth;
                for (int refine = 0; refine < 5; refine++)
                {
                    float mid = (lo + hi) * 0.5f;
                    Float3 midPos = rayOrigin + reflDir * mid;
                    float midRayDepth = -midPos.z;
                    if (midRayDepth <= 0.05f)
                    {
                        lo = mid;
                        continue;
                    }

                    Float2 midUv = ProjectViewPositionToUv(
                        midPos, midRayDepth, projM11, projM22,
                        Constants.ProjectionOffsetX, Constants.ProjectionOffsetY, isOrthographic);
                    float midSceneDepth = NormalDepthTexture.SampleLevel(PointClamp, Clamp(midUv, new Float2(0.0f), new Float2(1.0f)), 0.0f).w;
                    if (midSceneDepth > 0.0001f && midRayDepth > midSceneDepth)
                    {
                        hi = mid;
                        refinedUv = midUv;
                        refinedRayDepth = midRayDepth;
                        refinedSceneDepth = midSceneDepth;
                    }
                    else
                    {
                        lo = mid;
                    }
                }

                float refinedDiff = refinedRayDepth - refinedSceneDepth;
                float adaptiveThickness = Constants.Thickness * (1.0f + refinedRayDepth * 0.05f);
                if (refinedDiff > 0.0f && refinedDiff < adaptiveThickness)
                {
                    hit = true;
                    hitUv = refinedUv;
                    hitT = hi;
                    break;
                }
            }

            prevT = t;
        }

        if (!hit)
        {
            return new Float4(baseColor, 1.0f);
        }

        // Screen-edge vignette fade, distance fade, and backward-facing fade.
        Float2 edgeDist = Min(hitUv, new Float2(1.0f) - hitUv);
        float edgeFade = Saturate(Min(edgeDist.x, edgeDist.y) * 12.5f);
        float distFade = Saturate(1.0f - hitT / Max(maxDist, 0.001f));
        float facingFade = Saturate(1.0f - Max(reflDir.z, 0.0f) * 2.85f);

        // Schlick Fresnel grazing boost (F0 = 0.04 dielectric baseline).
        float nDotV = Saturate(Dot(-viewDir, viewNormal));
        float oneMinus = 1.0f - nDotV;
        float oneMinus2 = oneMinus * oneMinus;
        float fresnel = 0.04f + 0.96f * (oneMinus2 * oneMinus2 * oneMinus);

        float reflWeight = Saturate(fresnel * Constants.Intensity * edgeFade * distFade * facingFade);
        Float3 reflColor = SanitizeColor(ColorTexture.SampleLevel(LinearClamp, Clamp(hitUv, new Float2(0.0f), new Float2(1.0f)), 0.0f).xyz);

        // Energy-preserving blend into HDR color.
        Float3 finalColor = Lerp(baseColor, reflColor, reflWeight);
        return new Float4(SanitizeColor(finalColor), 1.0f);
    }

    private static Float3 SanitizeColor(Float3 c) => Min(Max(c, new Float3(0.0f)), new Float3(65504.0f));

    private static Float2 ProjectViewPositionToUv(
        Float3 viewPosition,
        float depth,
        float projM11,
        float projM22,
        float projectionOffsetX,
        float projectionOffsetY,
        bool isOrthographic)
    {
        float ndcX = isOrthographic
            ? viewPosition.x * projM11 + projectionOffsetX
            : viewPosition.x * projM11 / depth - projectionOffsetX;
        float ndcY = isOrthographic
            ? viewPosition.y * projM22 + projectionOffsetY
            : viewPosition.y * projM22 / depth - projectionOffsetY;
        return new Float2(ndcX * 0.5f + 0.5f, 0.5f - ndcY * 0.5f);
    }

    /// <summary>Per-draw SSR root constants.</summary>
    internal struct SsrConstants
    {
        /// <summary>HDR color texture bindless index.</summary>
        public uint ColorTextureIndex;
        /// <summary>Linear normal-depth texture bindless index.</summary>
        public uint DepthTextureIndex;
        /// <summary>Reflection blend intensity.</summary>
        public float Intensity;
        /// <summary>Maximum raymarch distance in world units.</summary>
        public float MaxDistance;
        /// <summary>Depth hit thickness threshold in world units.</summary>
        public float Thickness;
        /// <summary>Projection X offset (M31 for perspective, M41 for orthographic).</summary>
        public float ProjectionOffsetX;
        /// <summary>Projection Y offset (M32 for perspective, M42 for orthographic).</summary>
        public float ProjectionOffsetY;
        /// <summary>One for orthographic projection, zero for perspective.</summary>
        public float IsOrthographic;
        /// <summary>View matrix column 0 in xyz, projection M11 in w.</summary>
        public Float4 ViewCol0ProjX;
        /// <summary>View matrix column 1 in xyz, projection M22 in w.</summary>
        public Float4 ViewCol1ProjY;
        /// <summary>View matrix column 2 in xyz, camera far plane in w.</summary>
        public Float4 ViewCol2Far;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        /// <summary>Clip-space position.</summary>
        [SvPosition] public Float4 Position;
        /// <summary>Normalized screen UV.</summary>
        public Float2 UV;
    }
}
