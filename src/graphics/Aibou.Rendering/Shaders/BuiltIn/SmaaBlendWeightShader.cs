using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

[AibouShader("AibouSmaaBlendWeights", LogicalPath = "Passes/SmaaBlendWeights")]
internal static partial class SmaaBlendWeightShader
{
    private const int MaximumSearchSteps = 12;

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static BlendConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.EdgeTextureIndex")]
    private static GpuTexture2D<Float4> EdgeTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut BlendVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        output.UV = uv;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 BlendPS(VSOut input)
    {
        if (Constants.Enabled == 0u)
        {
            return new Float4(0.0f);
        }

        UInt2 dimensions = EdgeTexture.GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float4 edge = Sample(input.UV);
        float leftWeight = edge.x > 0.5f
            ? SearchCoverage(input.UV, texel, new Float2(0.0f, -1.0f), new Float2(0.0f, 1.0f), true)
            : 0.0f;
        float topWeight = edge.y > 0.5f
            ? SearchCoverage(input.UV, texel, new Float2(-1.0f, 0.0f), new Float2(1.0f, 0.0f), false)
            : 0.0f;
        float diagonal0Weight = edge.z > 0.5f
            ? DiagonalCoverage(input.UV, texel, new Float2(-1.0f, -1.0f), new Float2(1.0f, 1.0f), true)
            : 0.0f;
        float diagonal1Weight = edge.w > 0.5f
            ? DiagonalCoverage(input.UV, texel, new Float2(1.0f, -1.0f), new Float2(-1.0f, 1.0f), false)
            : 0.0f;
        return new Float4(leftWeight, topWeight, diagonal0Weight, diagonal1Weight);
    }

    private static float SearchCoverage(
        Float2 uv,
        Float2 texel,
        Float2 negativeDirection,
        Float2 positiveDirection,
        bool vertical)
    {
        float negative = SearchSpan(uv, texel, negativeDirection, vertical);
        float positive = SearchSpan(uv, texel, positiveDirection, vertical);
        float extent = negative + positive + 1.0f;
        float area = extent / (extent + 2.0f);
        float balance = (Min(negative, positive) + 1.0f) / (Max(negative, positive) + 1.0f);
        float cornerCrossings = SearchCrossings(uv, texel, negativeDirection, positiveDirection, vertical);
        return Saturate(area * (0.65f + 0.35f * balance) / (1.0f + 0.35f * cornerCrossings));
    }

    private static float SearchSpan(Float2 uv, Float2 texel, Float2 direction, bool vertical)
    {
        float span = 0.0f;
        for (int step = 0; step < MaximumSearchSteps; step++)
        {
            Float2 sampleUv = uv + direction * texel * (float)(step + 1);
            Float4 edge = Sample(sampleUv);
            float primary = vertical ? edge.x : edge.y;
            float crossing = vertical ? edge.y : edge.x;
            if (primary <= 0.5f || crossing > 0.5f)
            {
                break;
            }
            span += 1.0f;
        }
        return span;
    }

    private static float SearchCrossings(
        Float2 uv,
        Float2 texel,
        Float2 negativeDirection,
        Float2 positiveDirection,
        bool vertical)
    {
        float crossings = 0.0f;
        for (int side = 0; side < 2; side++)
        {
            Float2 direction = side == 0 ? negativeDirection : positiveDirection;
            for (int step = 0; step < MaximumSearchSteps; step++)
            {
                Float2 sampleUv = uv + direction * texel * (float)(step + 1);
                Float4 edge = Sample(sampleUv);
                float primary = vertical ? edge.x : edge.y;
                float crossing = vertical ? edge.y : edge.x;
                if (primary <= 0.5f)
                {
                    break;
                }
                if (crossing > 0.5f)
                {
                    crossings += 1.0f;
                    break;
                }
            }
        }
        return crossings;
    }

    private static float DiagonalCoverage(
        Float2 uv,
        Float2 texel,
        Float2 negativeDirection,
        Float2 positiveDirection,
        bool firstOrientation)
    {
        float negative = SearchDiagonal(uv, texel, negativeDirection, firstOrientation);
        float positive = SearchDiagonal(uv, texel, positiveDirection, firstOrientation);
        float extent = negative + positive + 1.0f;
        float area = extent / (extent + 2.0f);
        float balance = (Min(negative, positive) + 1.0f) / (Max(negative, positive) + 1.0f);
        return Saturate(area * (0.5f + 0.5f * balance));
    }

    private static float SearchDiagonal(Float2 uv, Float2 texel, Float2 direction, bool firstOrientation)
    {
        float span = 0.0f;
        for (int step = 0; step < MaximumSearchSteps; step++)
        {
            Float4 edge = Sample(uv + direction * texel * (float)(step + 1));
            float diagonal = firstOrientation ? edge.z : edge.w;
            if (diagonal <= 0.5f)
            {
                break;
            }
            span += 1.0f;
        }
        return span;
    }

    private static Float4 Sample(Float2 uv) => EdgeTexture.SampleLevel(LinearClamp, uv, 0.0f);

    internal struct BlendConstants
    {
        public uint EdgeTextureIndex;
        public uint Enabled;
        public uint Padding0;
        public uint Padding1;
    }

    internal struct VSOut
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }
}
