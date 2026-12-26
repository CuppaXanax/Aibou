using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxSprites")]
internal static partial class VfxSpriteShader
{
    internal struct Camera
    {
        public Float4 X, Y, Z, W;
        public Float4 Scale;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Local;
        public Float4 Tint;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Camera View;

    [ShaderBinding(0, 1)]
    internal static GpuStructuredBuffer<VfxPoint> Points;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings SpriteVS([SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VfxPoint p = Points[instanceId];
        Float4 world = new Float4(p.Position, 1.0f);
        Float4 clip = new Float4(Dot(world, View.X), Dot(world, View.Y), Dot(world, View.Z), Dot(world, View.W));
        Float2 local = new Float2((vertexId << 1) & 2u, vertexId & 2u) * 2.0f - new Float2(1.0f, 1.0f);
        float c = Cos(p.Rotation);
        float s = Sin(p.Rotation);
        Float2 axes = new Float2(local.x * View.Scale.z, local.y);
        Float2 delta = new Float2(c * axes.x - s * axes.y, s * axes.x + c * axes.y);
        float size = p.Alive == 0u ? 0.0f : Max(0.0f, p.Size);
        Varyings o;
        o.Position = clip + new Float4(delta * View.Scale.xy * (size * clip.w), 0.0f, 0.0f);
        o.Local = local;
        o.Tint = p.Color;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SpritePS(Varyings input)
    {
        float falloff = Saturate(1.0f - Dot(input.Local, input.Local));
        float alpha = Saturate(input.Tint.w) * falloff * falloff;
        return new Float4(input.Tint.xyz * alpha, alpha);
    }
}
