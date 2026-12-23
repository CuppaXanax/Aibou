using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("ShaderBindingProbe")]
internal static partial class ShaderBindingProbe
{
    internal struct Payload
    {
        public Float4 First;
        public Float4x4 Pad0;
        public Float4x4 PadA;
        public Float4 Middle;
        public Float4x4 Pad1;
        public Float4 PadB, PadC, Last;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Payload Data;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VertexMain([SvVertexId] uint index)
    {
        Varyings output;
        output.Position = new Float4(((index << 1) & 2u) * 2f - 1f, 1f - (index & 2u) * 2f, 0f, 1f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 PixelMain(Varyings input) =>
        new Float4(Data.First.x, Data.Middle.y, Data.Last.z, Data.Last.w);
}
