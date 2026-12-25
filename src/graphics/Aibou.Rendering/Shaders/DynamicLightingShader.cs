using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders;

[AibouShader("AibouDynamicLighting", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class DynamicLightingShader
{
    internal struct ConstantsData
    {
        public uint Width;
        public uint Height;
        public uint InputWidth;
        public uint InputHeight;
        public uint DataIndex;
        public uint NormalDepthIndex;
        public uint ResultIndex;
        public float Intensity;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static ConstantsData Constants;

    [ShaderBinding(1, 0, Space = 4, BindlessIndexField = "Constants.DataIndex")]
    private static GpuStructuredBuffer<Float4> Data;

    [ShaderBinding(1, 1, Space = 1, BindlessIndexField = "Constants.NormalDepthIndex")]
    private static GpuTexture2D<Float4> NormalDepthTexture;

    [ShaderBinding(1, 2, Space = 2, BindlessIndexField = "Constants.ResultIndex")]
    private static GpuRwTexture2D<Float4> ResultTexture;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void DynamicLightingCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint px = dtid.x;
        uint py = dtid.y;
        if (px >= Constants.Width || py >= Constants.Height
            || Constants.InputWidth == 0u || Constants.InputHeight == 0u)
        {
            return;
        }

        float intensity = Constants.Intensity;
        if (!IsFinite(intensity) || intensity <= 0.0f)
        {
            return;
        }

        Float4 targetNormalDepth = NormalDepthTexture.Load(new Int3((int)px, (int)py, 0));
        Float3 targetNormal = targetNormalDepth.xyz;
        float targetDepth = targetNormalDepth.w;
        if (!IsFinite(targetNormal.x) || !IsFinite(targetNormal.y) || !IsFinite(targetNormal.z)
            || !IsFinite(targetDepth))
        {
            return;
        }

        float targetNormalLengthSquared = Dot(targetNormal, targetNormal);
        if (!IsFinite(targetNormalLengthSquared))
        {
            return;
        }
        bool targetHasSurface = targetDepth > 0.0005f && targetNormalLengthSquared > 1e-5f;
        bool targetIsSky = targetDepth <= 0.0005f && targetNormalLengthSquared <= 1e-5f;
        if (targetHasSurface)
        {
            targetNormal = targetNormal / Sqrt(targetNormalLengthSquared);
        }
        else if (!targetIsSky)
        {
            return;
        }

        float sourceX = (((float)px + 0.5f) * (float)Constants.InputWidth / (float)Constants.Width) - 0.5f;
        float sourceY = (((float)py + 0.5f) * (float)Constants.InputHeight / (float)Constants.Height) - 0.5f;
        float sourceFloorX = Floor(sourceX);
        float sourceFloorY = Floor(sourceY);
        int x0 = Max((int)sourceFloorX, 0);
        int y0 = Max((int)sourceFloorY, 0);
        int x1 = Min((int)sourceFloorX + 1, (int)Constants.InputWidth - 1);
        int y1 = Min((int)sourceFloorY + 1, (int)Constants.InputHeight - 1);
        float tx = sourceX - sourceFloorX;
        float ty = sourceY - sourceFloorY;
        float depthTolerance = Max(0.01f, targetDepth * 0.02f);

        Float3 radianceSum = new Float3(0.0f);
        float weightSum = 0.0f;
        for (uint oy = 0u; oy < 2u; oy++)
        {
            int sampleY = oy == 0u ? y0 : y1;
            float weightY = oy == 0u ? 1.0f - ty : ty;
            for (uint ox = 0u; ox < 2u; ox++)
            {
                int sampleX = ox == 0u ? x0 : x1;
                float weightX = ox == 0u ? 1.0f - tx : tx;
                uint pixelIndex = (uint)sampleY * Constants.InputWidth + (uint)sampleX;
                Float4 radianceAndDepth = Data[pixelIndex * 2u];
                Float4 normalAndCoverage = Data[pixelIndex * 2u + 1u];

                float coverage = normalAndCoverage.w;
                if (coverage != 1.0f && coverage != 2.0f)
                {
                    continue;
                }

                Float3 sampleNormal = normalAndCoverage.xyz;
                float sampleDepth = radianceAndDepth.w;
                if (!IsFinite(radianceAndDepth.x) || !IsFinite(radianceAndDepth.y) || !IsFinite(radianceAndDepth.z)
                    || !IsFinite(sampleDepth) || sampleDepth <= 0.0f
                    || !IsFinite(sampleNormal.x) || !IsFinite(sampleNormal.y) || !IsFinite(sampleNormal.z))
                {
                    continue;
                }

                float sampleNormalLengthSquared = Dot(sampleNormal, sampleNormal);
                if (!IsFinite(sampleNormalLengthSquared) || sampleNormalLengthSquared <= 1e-5f)
                {
                    continue;
                }
                sampleNormal = sampleNormal / Sqrt(sampleNormalLengthSquared);

                bool glassVisible = coverage == 2.0f && (targetIsSky || sampleDepth < targetDepth);
                bool depthMatches = Abs(sampleDepth - targetDepth) <= depthTolerance;
                bool normalMatches = targetHasSurface && Dot(sampleNormal, targetNormal) >= 0.75f;
                if (!glassVisible && (!targetHasSurface || !depthMatches || !normalMatches))
                {
                    continue;
                }

                float weight = weightX * weightY;
                if (weight <= 0.0f)
                {
                    continue;
                }
                radianceSum += radianceAndDepth.xyz * weight;
                weightSum += weight;
            }
        }

        if (!IsFinite(weightSum) || weightSum <= 1e-6f)
        {
            return;
        }

        Float3 upsampledRadiance = radianceSum / weightSum;
        if (!IsFinite(upsampledRadiance.x) || !IsFinite(upsampledRadiance.y) || !IsFinite(upsampledRadiance.z))
        {
            return;
        }

        UInt2 coord = new UInt2(px, py);
        Float4 hdr = ResultTexture.Load(coord);
        if (!IsFinite(hdr.x) || !IsFinite(hdr.y) || !IsFinite(hdr.z))
        {
            return;
        }

        Float3 composited = Lerp(hdr.xyz, upsampledRadiance, Saturate(intensity));
        if (!IsFinite(composited.x) || !IsFinite(composited.y) || !IsFinite(composited.z))
        {
            return;
        }
        ResultTexture.Store(coord, new Float4(composited, hdr.w));
    }

    private static bool IsFinite(float value) => value <= 3.4028234e+38f && value >= -3.4028234e+38f;
}
