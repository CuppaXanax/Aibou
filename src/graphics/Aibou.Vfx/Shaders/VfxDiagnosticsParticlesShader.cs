using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxDiagnosticsParticles")]
internal static partial class VfxDiagnosticsParticlesShader
{
    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 Local;
        public Float4 Tint;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static VfxDiagnosticsGpuShader.Constants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<VfxPoint> Particles;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings DiagnosticsVS([SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VfxPoint particle = Particles[instanceId];
        float spacing = Constants.GridOriginSpacing.w;
        Float3 gridPosition = (particle.Position - Constants.GridOriginSpacing.xyz) / spacing;
        bool onSlice = Constants.GridDepth == 1u ||
            Abs(Floor(gridPosition.z + 0.5f) - (float)Constants.Slice) < 0.5f;
        bool inside = particle.Alive != 0u && onSlice &&
            gridPosition.x >= 0.0f && gridPosition.x <= (float)(Constants.GridWidth - 1u) &&
            gridPosition.y >= 0.0f && gridPosition.y <= (float)(Constants.GridHeight - 1u);
        float normalizedAge = particle.Lifetime > 1e-6f
            ? Saturate(particle.Age / particle.Lifetime) : 1.0f;
        Float2 local = new Float2((vertexId << 1) & 2u, vertexId & 2u) * 2.0f -
            new Float2(1.0f, 1.0f);
        float clipX = -1.0f + 2.0f * gridPosition.x / (float)Max(1u, Constants.GridWidth - 1u) * 0.75f;
        float clipY = -1.0f + 2.0f * gridPosition.y / (float)Max(1u, Constants.GridHeight - 1u);
        Float2 pixelRadius = new Float2(5.0f / (float)Constants.OutputWidth, 5.0f / (float)Constants.OutputHeight);
        Varyings output;
        output.Position = new Float4(new Float2(clipX, clipY) + local * pixelRadius, 0.0f, 1.0f);
        output.Local = local;
        output.Tint = new Float4(1.0f, Lerp(0.85f, 0.28f, normalizedAge), 0.08f, inside ? 1.0f : 0.0f);
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 DiagnosticsPS(Varyings input)
    {
        float distanceSquared = Dot(input.Local, input.Local);
        float coverage = Saturate((1.0f - distanceSquared) * 4.0f);
        float alpha = input.Tint.w * coverage;
        return new Float4(input.Tint.xyz * alpha, alpha);
    }
}
