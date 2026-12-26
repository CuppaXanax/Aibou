using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>Single-pass subpixel morphological antialiasing over a display-encoded scene.</summary>
[AibouShader("AibouSmaa", LogicalPath = "Passes/Smaa")]
internal static partial class SmaaShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static SmaaConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.LdrTextureIndex")]
    private static GpuTexture2D<Float4> LdrTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut SmaaVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        output.UV = uv;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SmaaPS(VSOut input)
    {
        Float3 center = Sample(input.UV);
        if (Constants.Enabled == 0u)
        {
            return new Float4(center, 1.0f);
        }

        UInt2 dimensions = LdrTexture.GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        Float2 up = new Float2(0.0f, -texel.y);
        Float2 down = new Float2(0.0f, texel.y);
        Float2 left = new Float2(-texel.x, 0.0f);
        Float2 right = new Float2(texel.x, 0.0f);
        Float3 north = Sample(input.UV + up);
        Float3 south = Sample(input.UV + down);
        Float3 west = Sample(input.UV + left);
        Float3 east = Sample(input.UV + right);
        float lumaCenter = Luma(center);
        float lumaNorth = Luma(north);
        float lumaSouth = Luma(south);
        float lumaWest = Luma(west);
        float lumaEast = Luma(east);
        float minimum = ShaderMath.Min(lumaCenter,
            ShaderMath.Min(ShaderMath.Min(lumaNorth, lumaSouth), ShaderMath.Min(lumaWest, lumaEast)));
        float maximum = ShaderMath.Max(lumaCenter,
            ShaderMath.Max(ShaderMath.Max(lumaNorth, lumaSouth), ShaderMath.Max(lumaWest, lumaEast)));
        float range = maximum - minimum;
        float threshold = ShaderMath.Max(0.035f, maximum * 0.08f);
        if (range <= threshold)
        {
            return new Float4(center, 1.0f);
        }

        Float3 northWest = Sample(input.UV + up + left);
        Float3 northEast = Sample(input.UV + up + right);
        Float3 southWest = Sample(input.UV + down + left);
        Float3 southEast = Sample(input.UV + down + right);
        float diagonalA = ShaderMath.Abs(Luma(northWest) - Luma(southEast));
        float diagonalB = ShaderMath.Abs(Luma(northEast) - Luma(southWest));
        float horizontalEdge = ShaderMath.Max(
            ShaderMath.Abs(lumaNorth - lumaCenter) + ShaderMath.Abs(lumaSouth - lumaCenter),
            ShaderMath.Abs(Luma(northWest) - Luma(southWest)) +
                ShaderMath.Abs(Luma(northEast) - Luma(southEast)));
        float verticalEdge = ShaderMath.Max(
            ShaderMath.Abs(lumaWest - lumaCenter) + ShaderMath.Abs(lumaEast - lumaCenter),
            ShaderMath.Abs(Luma(northWest) - Luma(northEast)) +
                ShaderMath.Abs(Luma(southWest) - Luma(southEast)));

        if (ShaderMath.Max(diagonalA, diagonalB) > ShaderMath.Max(horizontalEdge, verticalEdge) * 1.35f)
        {
            Float3 diagonal = diagonalA >= diagonalB
                ? (northWest + southEast) * 0.5f
                : (northEast + southWest) * 0.5f;
            float diagonalWeight = ShaderMath.Saturate(
                (ShaderMath.Max(diagonalA, diagonalB) - threshold) /
                ShaderMath.Max(range, 0.001f)) * 0.45f;
            return new Float4(ShaderMath.Lerp(center, diagonal, diagonalWeight), 1.0f);
        }

        bool blendVertically = horizontalEdge >= verticalEdge;
        Float3 pair = blendVertically ? (north + south) * 0.5f : (west + east) * 0.5f;
        float edgeStrength = ShaderMath.Max(horizontalEdge, verticalEdge);
        float blendWeight = ShaderMath.Saturate(
            (edgeStrength - threshold) / ShaderMath.Max(edgeStrength, 0.001f)) * 0.5f;
        return new Float4(ShaderMath.Lerp(center, pair, blendWeight), 1.0f);
    }

    private static Float3 Sample(Float2 uv) => LdrTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz;

    private static float Luma(Float3 color) =>
        ShaderMath.Dot(color, new Float3(0.299f, 0.587f, 0.114f));

    internal struct SmaaConstants
    {
        public uint LdrTextureIndex;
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
