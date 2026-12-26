using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

[AibouShader("AibouSmaaNeighborhood", LogicalPath = "Passes/SmaaNeighborhood")]
internal static partial class SmaaNeighborhoodShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static NeighborhoodConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 1, BindlessIndexField = "Constants.BlendTextureIndex")]
    private static GpuTexture2D<Float4> BlendTexture;

    [ShaderBinding(1, 2, Register = 2)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut NeighborhoodVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        output.UV = uv;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 NeighborhoodPS(VSOut input)
    {
        Float3 center = SampleColor(input.UV);
        if (Constants.Enabled == 0u)
        {
            return new Float4(center, 1.0f);
        }

        UInt2 dimensions = ColorTexture.GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float4 weights = SampleWeights(input.UV);
        float left = weights.x;
        float top = weights.y;
        float right = SampleWeights(input.UV + new Float2(texel.x, 0.0f)).x;
        float bottom = SampleWeights(input.UV + new Float2(0.0f, texel.y)).y;
        float diagonal0 = weights.z;
        float diagonal1 = weights.w;
        float horizontal = Max(left, right);
        float vertical = Max(top, bottom);
        float diagonal = Max(diagonal0, diagonal1);

        if (diagonal > horizontal && diagonal > vertical)
        {
            Float3 firstPair = (SampleColor(input.UV + texel * new Float2(-1.0f, -1.0f)) +
                SampleColor(input.UV + texel)) * 0.5f;
            Float3 secondPair = (SampleColor(input.UV + texel * new Float2(1.0f, -1.0f)) +
                SampleColor(input.UV + texel * new Float2(-1.0f, 1.0f))) * 0.5f;
            Float3 pair = diagonal0 >= diagonal1 ? firstPair : secondPair;
            return new Float4(Lerp(center, pair, Saturate(diagonal * 0.5f)), 1.0f);
        }

        if (horizontal >= vertical)
        {
            float total = left + right;
            if (total <= 0.001f)
            {
                return new Float4(center, 1.0f);
            }
            Float3 pair = (center + SampleColor(input.UV - new Float2(texel.x, 0.0f)) * left +
                SampleColor(input.UV + new Float2(texel.x, 0.0f)) * right) / (1.0f + total);
            return new Float4(pair, 1.0f);
        }

        float verticalTotal = top + bottom;
        if (verticalTotal <= 0.001f)
        {
            return new Float4(center, 1.0f);
        }
        Float3 verticalPair = (center + SampleColor(input.UV - new Float2(0.0f, texel.y)) * top +
            SampleColor(input.UV + new Float2(0.0f, texel.y)) * bottom) / (1.0f + verticalTotal);
        return new Float4(verticalPair, 1.0f);
    }

    private static Float3 SampleColor(Float2 uv) => ColorTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz;
    private static Float4 SampleWeights(Float2 uv) => BlendTexture.SampleLevel(LinearClamp, uv, 0.0f);

    internal struct NeighborhoodConstants
    {
        public uint ColorTextureIndex;
        public uint BlendTextureIndex;
        public uint Enabled;
        public uint Padding0;
    }

    internal struct VSOut
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }
}
