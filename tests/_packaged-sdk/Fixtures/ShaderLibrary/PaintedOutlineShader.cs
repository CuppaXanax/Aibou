using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace PackagedSdkReplay.Library;

[AibouShader("PackagedLibraryOutline")]
[ShaderProgram("Ink", ShaderProgramKind.Graphics, nameof(InkVS), nameof(InkPS))]
[ShaderSurface("Paint", ShaderSurfaceFamily.Standard)]
[ShaderSurfacePass("Paint", ShaderSurfacePass.Outline, "Ink")]
public static partial class PaintedOutlineShader
{
    internal struct Vertex
    {
        [VertexInput("POSITION")]
        public Float3 Position;
    }

    internal struct Varyings
    {
        [SvPosition]
        public Float4 Position;
    }

    internal struct Targets
    {
        [SvTarget(0)]
        public Float4 Color;
        [SvTarget(1)]
        public Float2 Motion;
        [SvTarget(2)]
        public Float4 Indirect;
        [SvTarget(3)]
        public Float4 NormalDepth;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings InkVS(Vertex input)
    {
        Varyings output;
        output.Position = new Float4(input.Position, 1f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    internal static Targets InkPS(Varyings input)
    {
        Targets output;
        output.Color = new Float4(0.35f, 0.04f, 0.6f, 1f);
        output.Motion = new Float2(0f, 0f);
        output.Indirect = new Float4(0f, 0f, 0f, 0f);
        output.NormalDepth = new Float4(0f, 0f, 1f, input.Position.z);
        return output;
    }
}
