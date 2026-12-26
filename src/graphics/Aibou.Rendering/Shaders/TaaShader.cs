using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.TaaTemporalReconstruction;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Temporal anti-aliasing and temporal upscaling resolve with 3x3 closest-depth velocity dilation,
/// Catmull-Rom history reprojection, YCoCg variance clipping, and optional contrast-adaptive sharpening.
/// </summary>
[AibouShader("AibouTaa", LogicalPath = "Passes/Taa")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1823:Avoid unused private fields", Justification = "Shader binding fields reserve explicit bind-group layout slots for the shader source generator.")]
internal static partial class TaaShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, Register = 0, DynamicOffset = true)]
    private static TaaConstants Constants;

    [ConstantBuffer]
    [ShaderBinding(0, 1, Register = 2, DynamicOffset = true)]
    private static Modules.BindingsModule.LightingConstants UnusedLightingConst;

    [ShaderBinding(1, 0, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 1, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "Constants.HistoryTextureIndex")]
    private static GpuTexture2D<Float4> HistoryTexture;

    [ShaderBinding(1, 2, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "Constants.MotionTextureIndex")]
    private static GpuTexture2D<Float4> MotionTexture;

    [ShaderBinding(1, 3, SampleType = ShaderBindingSampleType.UnfilterableFloat, BindlessIndexField = "Constants.DepthTextureIndex")]
    private static GpuTexture2D<Float4> DepthTexture;

    [ShaderBinding(1, 4, Register = 2, SamplerType = ShaderBindingSamplerType.NonFiltering)]
    private static GpuSampler PointClamp;

    [ShaderBinding(1, 5, Register = 0)]
    private static GpuSampler UnusedLinearWrap;

    /// <summary>Generates a full-screen triangle.</summary>
    /// <param name="vertexId">The vertex index.</param>
    /// <returns>Clip-space position and UV.</returns>
    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut TaaVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    internal struct ResolveOutput
    {
        [SvTarget(0)] public Float4 ColorDepth;
        [SvTarget(1)] public Float4 Color;
    }

    /// <summary>Resolves current HDR color against the reprojected temporal history.</summary>
    /// <param name="input">Full-screen interpolants.</param>
    /// <returns>Temporally anti-aliased HDR color.</returns>
    [ShaderEntry(ShaderStageKind.Pixel)]
    internal static ResolveOutput TaaPS(VSOut input)
    {
        Float2 colorTexel = new Float2(Constants.InvColorWidth, Constants.InvColorHeight);
        Float2 outputTexel = new Float2(Constants.InvOutputWidth, Constants.InvOutputHeight);
        Float2 rasterUv = RasterUv(input.UV, new Float2(Constants.JitterX, Constants.JitterY));
        Float2 sourcePos = rasterUv / colorTexel;
        Float2 nearest = Floor(sourcePos) + new Float2(0.5f);
        Float2 centerUv = Clamp(nearest * colorTexel, new Float2(0.0f), new Float2(1.0f));
        float currentDepth = Clamp(DepthTexture.SampleLevel(PointClamp, centerUv, 0.0f).w, 0.0f, 65504.0f);

        // 3x3 closest-depth velocity dilation for crisp moving silhouettes.
        float closestDepth = currentDepth > 0.0001f ? currentDepth : 1.0e30f;
        Float2 closestUv = centerUv;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                Float2 sampleUv = Clamp((nearest + new Float2((float)dx, (float)dy)) * colorTexel, new Float2(0.0f), new Float2(1.0f));
                float d = DepthTexture.SampleLevel(PointClamp, sampleUv, 0.0f).w;
                if (d > 0.0001f && d < closestDepth)
                {
                    closestDepth = d;
                    closestUv = sampleUv;
                }
            }
        }

        Float2 velocity = new Float2(0.0f);
        if (closestDepth < 1.0e20f)
        {
            Float2 mvRaw = MotionTexture.SampleLevel(PointClamp, closestUv, 0.0f).xy;
            velocity = DisplayMotion(mvRaw, new Float2(Constants.JitterDeltaX, Constants.JitterDeltaY));
        }

        Float2 prevUv = input.UV - velocity;
        bool inBounds = prevUv.x >= 0.0f && prevUv.x <= 1.0f && prevUv.y >= 0.0f && prevUv.y <= 1.0f;
        float reprojectedDepth = inBounds && Constants.HistoryValid > 0.5f
            ? HistoryTexture.SampleLevel(PointClamp, prevUv, 0.0f).w : 0.0f;
        float depthConfidence = inBounds
            ? DepthConfidence(currentDepth, reprojectedDepth, Constants.DepthRejectionThreshold)
            : 0.0f;

        // Reconstruct the stable display sample from the same 3x3 footprint as the variance box.
        Float3 filtered = new Float3(0.0f);
        float filterSum = 0.0f;
        Float3 minRgb = new Float3(65504.0f);
        Float3 maxRgb = new Float3(0.0f);
        Float3 m1 = new Float3(0.0f);
        Float3 m2 = new Float3(0.0f);
        Float3 minYcc = new Float3(1.0e10f);
        Float3 maxYcc = new Float3(-1.0e10f);

        for (int ny = -1; ny <= 1; ny++)
        {
            for (int nx = -1; nx <= 1; nx++)
            {
                Float2 tap = nearest + new Float2((float)nx, (float)ny);
                Float2 nUv = Clamp(tap * colorTexel, new Float2(0.0f), new Float2(1.0f));
                Float3 c = SanitizeColor(ColorTexture.SampleLevel(PointClamp, nUv, 0.0f).xyz);
                float filterWeight = ReconstructionWeight(tap.x - sourcePos.x) * ReconstructionWeight(tap.y - sourcePos.y);
                filtered += c * filterWeight;
                filterSum += filterWeight;
                minRgb = Min(minRgb, c);
                maxRgb = Max(maxRgb, c);
                Float3 ycc = RgbToYCoCg(c);
                m1 += ycc;
                m2 += ycc * ycc;
                minYcc = Min(minYcc, ycc);
                maxYcc = Max(maxYcc, ycc);
            }
        }

        Float3 center = Clamp(filtered / Max(filterSum, 1e-5f), minRgb, maxRgb);
        Float3 mean = m1 * (1.0f / 9.0f);
        Float3 resolved = center;
        if (Constants.HistoryValid > 0.5f && inBounds && depthConfidence > 0.0f && Constants.HistoryWeight > 0.0f)
        {
            Float3 variance = Max(m2 * (1.0f / 9.0f) - mean * mean, new Float3(0.0f));
            Float3 stddev = Sqrt(variance);
            Float3 clipMin = Max(minYcc, mean - stddev * 1.25f);
            Float3 clipMax = Min(maxYcc, mean + stddev * 1.25f);

            Float4 history = SampleHistoryCatmullRom(prevUv, outputTexel, currentDepth);
            Float3 historyRgb = SanitizeColor(history.xyz);
            Float3 historyYcc = RgbToYCoCg(historyRgb);
            Float3 clippedYcc = ClipToAabb(historyYcc, clipMin, clipMax);
            Float3 clippedRgb = Max(YCoCgToRgb(clippedYcc), new Float3(0.0f));

            float speed = Length(velocity);
            float motionAtten = Saturate(1.0f - speed * 8.0f);
            float edgeContrast = Max(maxYcc.x - minYcc.x, 0.0f) / Max(mean.x, 0.1f);
            float motionPixels = Length(new Float2(velocity.x / Max(outputTexel.x, 1e-6f), velocity.y / Max(outputTexel.y, 1e-6f)));
            float reactivity = ReactiveResponse(
                center,
                historyRgb,
                edgeContrast,
                motionPixels,
                4.0f,
                0.08f);
            // A foreground velocity dilated onto a newly visible surface is not its motion.
            if (closestDepth < 1.0e20f)
            {
                float sameSurface = DepthConfidence(currentDepth, closestDepth, Constants.DepthRejectionThreshold);
                reactivity = Max(reactivity, (1.0f - sameSurface) * Saturate(motionPixels));
            }
            float weight = ComputeHistoryWeight(
                Constants.HistoryWeight * (0.65f + 0.35f * motionAtten),
                reactivity,
                depthConfidence * history.w);

            // Karis inverse-luminance HDR weighting prevents bright specular flicker without recursive sharpening ringing.
            float lumaCurr = Dot(center, new Float3(0.2126f, 0.7152f, 0.0722f));
            float lumaHist = Dot(clippedRgb, new Float3(0.2126f, 0.7152f, 0.0722f));
            float wCurr = (1.0f - weight) / (1.0f + Max(lumaCurr, 0.0f));
            float wHist = weight / (1.0f + Max(lumaHist, 0.0f));
            resolved = (center * wCurr + clippedRgb * wHist) / Max(wCurr + wHist, 1e-5f);
        }

        ResolveOutput result = default;
        result.ColorDepth = new Float4(SanitizeColor(resolved), currentDepth);
        result.Color = new Float4(Sharpen(result.ColorDepth.xyz, YCoCgToRgb(mean), minRgb, maxRgb, Constants.Sharpening), 1.0f);
        return result;
    }

    private static Float4 SampleHistoryCatmullRom(Float2 uv, Float2 texel, float depth)
    {
        Float2 dims = new Float2(1.0f / Max(texel.x, 1e-6f), 1.0f / Max(texel.y, 1e-6f));
        Float2 pos = uv * dims - new Float2(0.5f);
        Float2 basePos = Floor(pos);
        Float2 f = Clamp(pos - basePos, new Float2(0.0f), new Float2(1.0f));
        Float2 f2 = f * f;
        Float2 f3 = f2 * f;

        // Catmull-Rom basis weights for taps at -1, 0, +1, +2.
        Float2 w0 = f2 - f3 * 0.5f - f * 0.5f;
        Float2 w1 = f3 * 1.5f - f2 * 2.5f + new Float2(1.0f);
        Float2 w2 = f2 * 2.0f - f3 * 1.5f + f * 0.5f;
        Float2 w3 = f3 * 0.5f - f2 * 0.5f;

        Float3 sum = new Float3(0.0f);
        float weightSum = 0.0f;
        for (int iy = -1; iy <= 2; iy++)
        {
            float wy = iy == -1 ? w0.y : iy == 0 ? w1.y : iy == 1 ? w2.y : w3.y;
            for (int ix = -1; ix <= 2; ix++)
            {
                // Skip the 4 outer corners to match the standard 12-tap sharp Catmull-Rom kernel.
                if ((ix == -1 || ix == 2) && (iy == -1 || iy == 2))
                {
                    continue;
                }

                float wx = ix == -1 ? w0.x : ix == 0 ? w1.x : ix == 1 ? w2.x : w3.x;
                float w = wx * wy;
                Float2 tapUv = Clamp((basePos + new Float2((float)ix + 0.5f, (float)iy + 0.5f)) * texel, new Float2(0.0f), new Float2(1.0f));
                Float4 tap = HistoryTexture.SampleLevel(PointClamp, tapUv, 0.0f);
                w *= DepthConfidence(depth, tap.w, Constants.DepthRejectionThreshold);
                sum += tap.xyz * w;
                weightSum += w;
            }
        }

        // Fade poorly supported footprints rather than amplifying negative lobes.
        float support = Saturate((weightSum - 0.25f) * 2.0f);
        return new Float4(sum / Max(weightSum, 0.25f), support);
    }

    private static Float3 RgbToYCoCg(Float3 rgb)
    {
        float y = rgb.x * 0.25f + rgb.y * 0.5f + rgb.z * 0.25f;
        float co = rgb.x * 0.5f - rgb.z * 0.5f;
        float cg = -rgb.x * 0.25f + rgb.y * 0.5f - rgb.z * 0.25f;
        return new Float3(y, co, cg);
    }

    private static Float3 YCoCgToRgb(Float3 ycc)
    {
        float r = ycc.x + ycc.y - ycc.z;
        float g = ycc.x + ycc.z;
        float b = ycc.x - ycc.y - ycc.z;
        return new Float3(r, g, b);
    }

    private static Float3 ClipToAabb(Float3 history, Float3 aabbMin, Float3 aabbMax)
    {
        Float3 extents = Max((aabbMax - aabbMin) * 0.5f, new Float3(1e-5f));
        Float3 boxCenter = (aabbMax + aabbMin) * 0.5f;
        Float3 delta = history - boxCenter;
        Float3 unit = Abs(delta / extents);
        float maxComp = Max(unit.x, Max(unit.y, unit.z));
        if (maxComp > 1.0f)
        {
            return boxCenter + delta / maxComp;
        }

        return Clamp(history, aabbMin, aabbMax);
    }

    private static Float3 SanitizeColor(Float3 c) => Min(Max(c, new Float3(0.0f)), new Float3(65504.0f));

    /// <summary>Per-draw TAA resolve root constants.</summary>
    internal struct TaaConstants
    {
        /// <summary>Current HDR color texture bindless index.</summary>
        public uint ColorTextureIndex;
        /// <summary>Previous temporal history texture bindless index.</summary>
        public uint HistoryTextureIndex;
        /// <summary>Screen-space motion vector texture bindless index.</summary>
        public uint MotionTextureIndex;
        /// <summary>Linear normal-depth texture bindless index.</summary>
        public uint DepthTextureIndex;
        /// <summary>Temporal history blend weight.</summary>
        public float HistoryWeight;
        /// <summary>Subtle contrast-adaptive sharpening strength.</summary>
        public float Sharpening;
        /// <summary>Horizontal sub-pixel jitter delta between current and previous frames.</summary>
        public float JitterDeltaX;
        /// <summary>Vertical sub-pixel jitter delta between current and previous frames.</summary>
        public float JitterDeltaY;
        /// <summary>Reciprocal internal render width.</summary>
        public float InvColorWidth;
        /// <summary>Reciprocal internal render height.</summary>
        public float InvColorHeight;
        /// <summary>Reciprocal output width.</summary>
        public float InvOutputWidth;
        /// <summary>Reciprocal output height.</summary>
        public float InvOutputHeight;
        /// <summary>1.0 when temporal history is valid, 0.0 on first frame or after resize.</summary>
        public float HistoryValid;
        /// <summary>Current horizontal projection jitter in normalized units.</summary>
        public float JitterX;
        /// <summary>Current vertical projection jitter in normalized units.</summary>
        public float JitterY;
        /// <summary>Relative depth mismatch tolerance for rejecting stale history.</summary>
        public float DepthRejectionThreshold;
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
