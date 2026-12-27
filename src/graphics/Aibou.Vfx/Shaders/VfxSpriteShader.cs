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
        public uint TextureEnabled, Pad0, Pad1, Pad2;
    }

    internal struct Lighting
    {
        public Float4 SunDirection, SunColor, Ambient;
        public Float4 PointPositionRange0, PointColor0;
        public Float4 PointPositionRange1, PointColor1;
        public Float4 PointPositionRange2, PointColor2;
        public Float4 PointPositionRange3, PointColor3;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Local;
        public Float4 Tint;
        public Float3 WorldPosition;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Camera View;

    [ShaderBinding(0, 1)]
    internal static GpuStructuredBuffer<VfxPoint> Points;
    [ConstantBuffer, ShaderBinding(0, 2)]
    internal static Lighting Lights;
    [ShaderBinding(0, 3)]
    internal static GpuTexture2D<Float4> SpriteTexture;
    [ShaderBinding(0, 4, SamplerType = ShaderBindingSamplerType.Filtering)]
    internal static GpuSampler LinearSampler;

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
        o.WorldPosition = p.Position;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 SpritePS(Varyings input)
    {
        float falloff = Saturate(1.0f - Dot(input.Local, input.Local));
        Float4 texel = View.TextureEnabled != 0u
            ? SpriteTexture.Sample(LinearSampler, input.Local * 0.5f + new Float2(0.5f, 0.5f))
            : new Float4(1.0f);
        float alpha = Saturate(input.Tint.w * texel.w) * falloff * falloff;
        Float3 normal = new Float3(0.0f, 0.0f, 1.0f);
        float sunDiffuse = Saturate(Dot(normal, Normalize(Lights.SunDirection.xyz)));
        Float3 illumination = Lights.Ambient.xyz + Lights.SunColor.xyz * sunDiffuse;
        illumination += PointContribution(input.WorldPosition, normal, Lights.PointPositionRange0, Lights.PointColor0);
        illumination += PointContribution(input.WorldPosition, normal, Lights.PointPositionRange1, Lights.PointColor1);
        illumination += PointContribution(input.WorldPosition, normal, Lights.PointPositionRange2, Lights.PointColor2);
        illumination += PointContribution(input.WorldPosition, normal, Lights.PointPositionRange3, Lights.PointColor3);
        return new Float4(input.Tint.xyz * texel.xyz * illumination * alpha, alpha);
    }

    private static Float3 PointContribution(Float3 position, Float3 normal, Float4 lightPositionRange, Float4 color)
    {
        Float3 delta = lightPositionRange.xyz - position;
        float distance = Length(delta);
        float attenuation = lightPositionRange.w > 0.0f ? Saturate(1.0f - distance / lightPositionRange.w) : 0.0f;
        Float3 direction = distance > 1e-5f ? delta / distance : new Float3(0.0f, 0.0f, 1.0f);
        return color.xyz * (attenuation * attenuation * Saturate(Dot(normal, direction)));
    }
}
