using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Immediate-mode 2D UI overlay shader: screen-space quads sampled from a bindless (D3D12) or fixed (WebGPU) texture.
/// </summary>
[AibouShader(Name = "AibouUi", HlslPath = BuiltInShaders.UiOverlayHlslPath, WgslPath = "Wgsl/Passes/UiOverlay.wgsl")]
internal static partial class UiOverlayShader
{
    [ConstantBuffer]
    [HlslBinding(0)]
    [WgslBinding(0, 0, HasDynamicOffset = true)]
    private static UiConstants Constants;

    [HlslBinding(0, 1)]
    private static GpuBindlessArray<GpuTexture2D<Float4>> BindlessTextures;

    [WgslBinding(1, 0)]
    private static GpuTexture2D<Float4> UiTexture;

    [HlslBinding(1)]
    [WgslBinding(1, 1)]
    private static GpuSampler LinearClamp;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut UiVS(VSIn input)
    {
        float ndcX = input.Position.x * Constants.InvWidth * 2.0f - 1.0f;
        float ndcY = 1.0f - input.Position.y * Constants.InvHeight * 2.0f;
        VSOut o;
        o.Position = new Float4(ndcX, ndcY, 0.0f, 1.0f);
        o.TexCoord = input.TexCoord;
        o.Color = input.Color;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 UiPS(VSOut input)
    {
        Float4 texel;
        if (ShaderTarget.IsWgsl)
        {
            texel = UiTexture.Sample(LinearClamp, input.TexCoord);
        }
        else
        {
            texel = BindlessTextures[ShaderMath.NonUniform(Constants.TextureIndex)].Sample(LinearClamp, input.TexCoord);
        }

        return texel * input.Color;
    }

    /// <summary>Per-draw UI constants (matches <c>UiOverlayPass</c> push data).</summary>
    internal struct UiConstants
    {
        public uint TextureIndex;
        public float InvWidth;
        public float InvHeight;
        public uint Pad;
    }

    /// <summary>UI vertex layout.</summary>
    internal struct VSIn
    {
        [VertexInput("POSITION")]
        public Float2 Position;

        [VertexInput("TEXCOORD")]
        public Float2 TexCoord;

        [VertexInput("COLOR")]
        public Float4 Color;
    }

    /// <summary>UI vertex-to-pixel varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Position;

        public Float2 TexCoord;

        public Float4 Color;
    }
}
