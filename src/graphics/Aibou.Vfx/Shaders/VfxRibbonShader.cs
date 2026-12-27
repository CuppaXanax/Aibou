using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxRibbon")]
internal static partial class VfxRibbonShader
{
    internal struct Vertex
    {
        public Float3 Position;
        public Float3 Normal;
        public Float2 Uv;
        public Float4 Color;
    }

    internal struct Camera
    {
        public Float4 X, Y, Z, W;
    }

    internal struct Lighting
    {
        public Float4 SunDirection, SunColor, Ambient;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Uv;
        public Float4 Color;
        public Float3 Normal;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Camera View;
    [ShaderBinding(0, 1)]
    internal static GpuStructuredBuffer<Vertex> Vertices;
    [ShaderBinding(0, 2)]
    internal static GpuStructuredBuffer<uint> Indices;
    [ConstantBuffer, ShaderBinding(0, 3)]
    internal static Lighting Lights;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings RibbonVS([SvVertexId] uint vertexId)
    {
        Vertex vertex = Vertices[Indices[vertexId]];
        Float4 world = new Float4(vertex.Position, 1.0f);
        Varyings output;
        output.Position = new Float4(Dot(world, View.X), Dot(world, View.Y), Dot(world, View.Z), Dot(world, View.W));
        output.Uv = vertex.Uv;
        output.Color = vertex.Color;
        output.Normal = vertex.Normal;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 RibbonPS(Varyings input)
    {
        float alpha = Saturate(input.Color.w);
        float diffuse = Saturate(Dot(Normalize(input.Normal), Normalize(Lights.SunDirection.xyz)));
        Float3 illumination = Lights.Ambient.xyz + Lights.SunColor.xyz * diffuse;
        return new Float4(input.Color.xyz * illumination * alpha, alpha);
    }
}
