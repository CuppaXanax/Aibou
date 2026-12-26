using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.BuiltIn;

[AibouShader("AibouSmaaEdge", LogicalPath = "Passes/SmaaEdge")]
internal static partial class SmaaEdgeShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static EdgeConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.ColorTextureIndex")]
    private static GpuTexture2D<Float4> ColorTexture;

    [ShaderBinding(1, 1, Register = 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static VSOut EdgeVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut output;
        output.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        output.UV = uv;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 EdgePS(VSOut input)
    {
        if (Constants.Enabled == 0u)
        {
            return new Float4(0.0f);
        }

        UInt2 dimensions = ColorTexture.GetDimensions();
        Float2 texel = new Float2(1.0f / (float)dimensions.x, 1.0f / (float)dimensions.y);
        float center = Luma(input.UV);
        float west = Luma(input.UV - new Float2(texel.x, 0.0f));
        float north = Luma(input.UV - new Float2(0.0f, texel.y));
        float east = Luma(input.UV + new Float2(texel.x, 0.0f));
        float south = Luma(input.UV + new Float2(0.0f, texel.y));
        float contrastVertical = Abs(center - west);
        float contrastHorizontal = Abs(center - north);
        float localContrast = Max(Max(contrastVertical, contrastHorizontal),
            Max(Abs(east - center), Abs(south - center)));
        float threshold = Max(Constants.AbsoluteThreshold, Max(center, localContrast) * Constants.RelativeThreshold);
        float adaptationThreshold = localContrast * Constants.LocalContrastFactor;
        float verticalEdge = contrastVertical >= threshold && contrastVertical >= adaptationThreshold ? 1.0f : 0.0f;
        float horizontalEdge = contrastHorizontal >= threshold && contrastHorizontal >= adaptationThreshold ? 1.0f : 0.0f;

        float northWest = Luma(input.UV + new Float2(-texel.x, -texel.y));
        float northEast = Luma(input.UV + new Float2(texel.x, -texel.y));
        float southWest = Luma(input.UV + new Float2(-texel.x, texel.y));
        float southEast = Luma(input.UV + new Float2(texel.x, texel.y));
        float diagonal0Contrast = Abs(northWest - southEast);
        float diagonal1Contrast = Abs(northEast - southWest);
        float diagonalThreshold = Max(threshold, Max(contrastVertical, contrastHorizontal) * 1.25f);
        float diagonal0 = diagonal0Contrast >= diagonalThreshold ? 1.0f : 0.0f;
        float diagonal1 = diagonal1Contrast >= diagonalThreshold ? 1.0f : 0.0f;
        return new Float4(verticalEdge, horizontalEdge, diagonal0, diagonal1);
    }

    private static float Luma(Float2 uv) =>
        Dot(ColorTexture.SampleLevel(LinearClamp, uv, 0.0f).xyz, new Float3(0.299f, 0.587f, 0.114f));

    internal struct EdgeConstants
    {
        public uint ColorTextureIndex;
        public uint Enabled;
        public float AbsoluteThreshold;
        public float RelativeThreshold;
        public float LocalContrastFactor;
        public float Padding0;
        public float Padding1;
        public float Padding2;
    }

    internal struct VSOut
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }
}
