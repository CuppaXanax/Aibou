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
        public uint DebugMode;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 1, BindlessIndexField = "Constants.InputIndex")]
    private static GpuTexture2D<Float4> Input;

    [ShaderBinding(1, 1, Space = 2, BindlessIndexField = "Constants.OutputIndex")]
    private static GpuRwTexture2D<Float4> Output;

    [ShaderBinding(1, 2, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    private static GpuTexture2D<Float4> NormalDepth;

    [ShaderBinding(1, 3, Space = 1, BindlessIndexField = "Constants.HistoryGeometryIndex")]
    private static GpuTexture2D<Float4> HistoryGeometry;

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
        if (centerColor.w <= 0.0f)
        {
            // No traced receiver: preserve the raster result.
            return;
        }
        if (Constants.DebugMode != 0u)
        {
            Output.Store(new UInt2(x, y), new Float4(centerColor.xyz, 1.0f));
            return;
        }

        Float4 centerNormalDepth = NormalDepth.Load(centerCoord);
        Float4 centerGeom = HistoryGeometry.Load(centerCoord);
        if (centerGeom.w < 0.0f || centerNormalDepth.w <= 0.0005f)
        {
            Output.Store(new UInt2(x, y), new Float4(centerColor.xyz, 1.0f));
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
        bool settled = centerColor.w >= 32.0f;
        float depthSigma = Max(0.02f, centerDepth * 0.03f);
        // Early path samples are too sparse for a tight luminance rejection test.
        float confidence = Saturate((centerColor.w - 1.0f) / 15.0f);
        float lumSigma = Max(0.15f, centerLum * 0.35f);
        int step = (int)Max(Constants.StepSize, 1u);
        int maxX = (int)Constants.Width - 1;
        int maxY = (int)Constants.Height - 1;

        Float3 sum = centerColor.xyz;
        float weightSum = 1.0f;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx == 0 && dy == 0) || (settled && dx != 0 && dy != 0))
                {
                    continue;
                }

                int nx = Min(Max((int)x + dx * step, 0), maxX);
                int ny = Min(Max((int)y + dy * step, 0), maxY);
                Int3 sampleCoord = new Int3(nx, ny, 0);
                Float4 sampleGeom = HistoryGeometry.Load(sampleCoord);
                if (sampleGeom.w < 0.0f)
                {
                    continue;
                }

                // A settled pixel only needs a small same-triangle reconstruction filter.
                if (settled)
                {
                    if (sampleGeom.w == centerGeom.w)
                    {
                        Float4 neighbor = Input.Load(sampleCoord);
                        float delta = (Luminance(neighbor.xyz) - centerLum) / lumSigma;
                        float tap = 1.0f / (1.0f + delta * delta);
                        sum += neighbor.xyz * tap;
                        weightSum += tap;
                    }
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
                float sampleLum = Luminance(sampleColor.xyz);
                float wLum = Lerp(1.0f, Exp(-Abs(centerLum - sampleLum) / lumSigma), confidence);

                float kernel = (dx == 0 || dy == 0) ? 0.5f : 0.25f;
                float weight = kernel * wDepth * wNormal * wLum;
                sum += sampleColor.xyz * weight;
                weightSum += weight;
            }
        }

        Float3 denoised = sum / Max(weightSum, 1e-6f);
        Output.Store(new UInt2(x, y), new Float4(denoised, 1.0f));
    }

    private static float Luminance(Float3 c) =>
        c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;
}
