using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.BuiltIn;

/// <summary>
/// Full-screen nearest-neighbor integer upscaling shader that centers a low-resolution virtual target
/// in the destination viewport at the largest integer scale factor with letterbox bars.
/// </summary>
[AibouShader("AibouIntegerUpscale", LogicalPath = "Passes/IntegerUpscale")]
internal static partial class IntegerUpscaleShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    private static UpscaleConstants Constants;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.SourceTextureIndex")]
    private static GpuTexture2D<Float4> SourceTexture;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut UpscaleVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        VSOut o;
        o.Position = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 UpscalePS(VSOut input)
    {
        int px = (int)ShaderMath.Floor(input.Position.x);
        int py = (int)ShaderMath.Floor(input.Position.y);
        int ox = (int)Constants.OffsetX;
        int oy = (int)Constants.OffsetY;
        int scale = (int)Constants.Scale;
        int scaledW = (int)Constants.SourceWidth * scale;
        int scaledH = (int)Constants.SourceHeight * scale;

        if (px < ox || py < oy || px >= ox + scaledW || py >= oy + scaledH)
        {
            return Constants.LetterboxColor;
        }

        int sx = (px - ox) / scale;
        int sy = (py - oy) / scale;
        Int3 coord = new Int3(sx, sy, 0);
        return SourceTexture.Load(coord);
    }

    /// <summary>Integer upscale parameters (12 DWORDs).</summary>
    internal struct UpscaleConstants
    {
        public uint SourceTextureIndex;
        public uint SourceWidth;
        public uint SourceHeight;
        public uint Scale;
        public uint OffsetX;
        public uint OffsetY;
        public uint Pad0;
        public uint Pad1;
        public Float4 LetterboxColor;
    }

    /// <summary>Full-screen triangle varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Position;

        public Float2 UV;
    }
}
