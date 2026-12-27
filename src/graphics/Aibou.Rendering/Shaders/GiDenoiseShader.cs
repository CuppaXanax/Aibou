using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Edge-aware À-Trous spatial denoiser for real-time dynamic global illumination and glossy reflections.
/// Preserves depth, normal, primitive-boundary, and luminance discontinuities without cross-wall bleeding.
/// </summary>
[AibouShader("AibouGiDenoise", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class GiDenoiseShader
{
    /// <summary>Root constants for <see cref="GiDenoiseShader"/>.</summary>
    internal struct ConstantsData
    {
        public uint Width;
        public uint Height;
        public uint InputIndex;
        public uint OutputIndex;
        public uint NormalDepthIndex;
        public uint HistoryGeometryIndex;
        public uint StepSize;
        public uint GeometryHasDepth;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    internal static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.InputIndex")]
    internal static GpuTexture2D<Float4> Input;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.OutputIndex")]
    internal static GpuRwTexture2D<Float4> Output;

    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    internal static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.HistoryGeometryIndex")]
    internal static GpuTexture2D<Float4> HistoryGeometry;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void GiDenoiseCS([SvDispatchThreadId] UInt3 dispatchThreadId)
    {
        uint x = dispatchThreadId.x;
        uint y = dispatchThreadId.y;
        if (x >= Constants.Width || y >= Constants.Height)
        {
            return;
        }

        Int3 centerCoord = new Int3((int)x, (int)y, 0);
        Float4 centerColor = Input.Load(centerCoord);
        bool finalPass = Constants.StepSize == 4u;
        if (centerColor.w <= 0.0f)
        {
            // Invalidate reused scratch pixels, but leave raster-only receivers in HDR untouched.
            if (!finalPass || Constants.GeometryHasDepth != 0u)
            {
                Output.Store(new UInt2(x, y), new Float4(0.0f));
            }
            return;
        }

        Float4 centerNormalDepth = NormalDepth.Load(centerCoord);
        Float4 centerGeom = HistoryGeometry.Load(centerCoord);
        if (centerGeom.w < 0.0f || centerNormalDepth.w <= 0.0005f)
        {
            Output.Store(new UInt2(x, y), new Float4(centerColor.xyz, finalPass ? 1.0f : 0.0001f));
            return;
        }

        Float3 centerNormal = centerNormalDepth.xyz;
        float centerNormalLenSq = Dot(centerNormal, centerNormal);
        if (centerNormalLenSq > 1e-8f)
        {
            centerNormal /= Sqrt(centerNormalLenSq);
        }

        float centerDepth = centerNormalDepth.w;
        float centerLum = Luminance(centerColor.xyz);
        bool firstPass = Constants.StepSize == 1u;
        // Alpha starts as sample count. Scratch alpha carries local luminance deviation.
        float noiseFloor = 0.004f + centerLum * 0.025f;
        float strength = firstPass ? 1.0f : Saturate((centerColor.w - noiseFloor) / (3.0f * noiseFloor));
        if (strength <= 0.0f)
        {
            Output.Store(new UInt2(x, y), new Float4(centerColor.xyz, finalPass ? 1.0f : centerColor.w));
            return;
        }
        float depthSigma = Max(0.02f, centerDepth * 0.03f);
        float confidence = firstPass ? Saturate((centerColor.w - 1.0f) / 15.0f) : 1.0f;
        float lumSigma = firstPass ? Max(0.05f, centerLum * 0.35f) : Max(noiseFloor, centerColor.w * 2.0f);
        int step = (int)Max(Constants.StepSize, 1u);
        int maxX = (int)Constants.Width - 1;
        int maxY = (int)Constants.Height - 1;

        Float3 sum = centerColor.xyz;
        float weightSum = 1.0f;
        float deltaSum = 0.0f;
        float deltaSquaredSum = 0.0f;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                {
                    continue;
                }

                int nx = Min(Max((int)x + dx * step, 0), maxX);
                int ny = Min(Max((int)y + dy * step, 0), maxY);
                Int3 sampleCoord = new Int3(nx, ny, 0);
                Float4 sampleGeom = HistoryGeometry.Load(sampleCoord);
                if (sampleGeom.w < 0.0f ||
                    (!firstPass && Constants.GeometryHasDepth == 0u && sampleGeom.w != centerGeom.w))
                {
                    continue;
                }

                Float4 sampleNormalDepth = NormalDepth.Load(sampleCoord);
                if (sampleNormalDepth.w <= 0.0005f)
                {
                    continue;
                }

                Float3 sampleNormal = sampleNormalDepth.xyz;
                float sampleNormalLenSq = Dot(sampleNormal, sampleNormal);
                if (sampleNormalLenSq > 1e-8f)
                {
                    sampleNormal /= Sqrt(sampleNormalLenSq);
                }

                float normalDot = Max(Dot(centerNormal, sampleNormal), 0.0f);
                if (normalDot < 0.85f)
                {
                    continue;
                }

                float depthDiff = Abs(centerDepth - sampleNormalDepth.w);
                float wDepth = Exp(-depthDiff / depthSigma);
                float wNormal = Pow(normalDot, 32.0f);

                Float4 sampleColor = Input.Load(sampleCoord);
                float delta = Luminance(sampleColor.xyz) - centerLum;
                float wLum = Exp(-Abs(delta) / (lumSigma * Lerp(2.5f, 1.0f, confidence)));

                float kernel = (dx == 0 || dy == 0) ? 0.5f : 0.25f;
                float weight = kernel * wDepth * wNormal * wLum;
                sum += sampleColor.xyz * weight;
                weightSum += weight;
                deltaSum += delta * weight;
                deltaSquaredSum += delta * delta * weight;
            }
        }

        float mean = deltaSum / weightSum;
        float variance = Max(0.0f, deltaSquaredSum / weightSum - mean * mean);
        float deviation = Max(0.0001f, Sqrt(variance));
        Float3 denoised = Lerp(centerColor.xyz, sum / weightSum, strength);
        Output.Store(new UInt2(x, y), new Float4(denoised, finalPass ? 1.0f : deviation));
    }

    private static float Luminance(Float3 c) =>
        c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;
}
