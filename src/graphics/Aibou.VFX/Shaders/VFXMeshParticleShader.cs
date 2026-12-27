using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

[AibouShader("AibouVFXLitMeshParticles")]
internal static partial class VFXMeshParticleShader
{
    internal struct Camera
    {
        public Float4 X, Y, Z, W;
        public Float4 Position;
    }

    internal struct Lighting
    {
        public Float4 SunDirection, SunColor, Ambient, Material;
        public Float4 BaseColor, Emissive;
        public uint TextureEnabled, Pad0, Pad1, Pad2;
        public Float4 PointPositionRange0, PointColor0;
        public Float4 PointPositionRange1, PointColor1;
        public Float4 PointPositionRange2, PointColor2;
        public Float4 PointPositionRange3, PointColor3;
    }

    internal struct MeshVertex
    {
        public Float3 Position;
        public Float3 Normal;
        public Float2 Uv;
    }

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float3 WorldPosition;
        public Float3 Normal;
        public Float4 Color;
        public Float2 Uv;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Camera View;
    [ShaderBinding(0, 1)]
    internal static GpuStructuredBuffer<VFXPoint> Particles;
    [ConstantBuffer, ShaderBinding(0, 2)]
    internal static Lighting Lights;
    [ShaderBinding(0, 3)]
    internal static GpuStructuredBuffer<MeshVertex> MeshVertices;
    [ShaderBinding(0, 4)]
    internal static GpuStructuredBuffer<uint> MeshIndices;
    [ConstantBuffer, ShaderBinding(0, 5)]
    internal static VFXMeshInfo MeshInfo;
    [ShaderBinding(0, 6)]
    internal static GpuTexture2D<Float4> BaseColorTexture;
    [ShaderBinding(0, 7, SamplerType = ShaderBindingSamplerType.Filtering)]
    internal static GpuSampler LinearSampler;

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings MeshVS([SvVertexId] uint vertexId, [SvInstanceId] uint instanceId)
    {
        VFXPoint particle = Particles[instanceId];
        uint index = MeshIndices[Min(vertexId, Max(MeshInfo.Counts.y, 1u) - 1u)];
        MeshVertex vertex = MeshVertices[Min(index, Max(MeshInfo.Counts.x, 1u) - 1u)];
        Float3 local = vertex.Position;
        Float3 localNormal = vertex.Normal;
        float c = Cos(particle.Rotation);
        float s = Sin(particle.Rotation);
        Float3 forward = particle.Velocity;
        float speed = Length(forward);
        if (speed > 1e-5f)
        {
            forward = forward / speed;
        }
        else
        {
            forward = new Float3(0.0f, 1.0f, 0.0f);
        }
        Float3 referenceUp = Abs(Dot(forward, new Float3(0.0f, 1.0f, 0.0f))) > 0.98f
            ? new Float3(0.0f, 0.0f, 1.0f) : new Float3(0.0f, 1.0f, 0.0f);
        Float3 side = Normalize(Cross(referenceUp, forward));
        Float3 up = Normalize(Cross(forward, side));
        Float3 rotatedSide = side * c + up * s;
        Float3 rotatedUp = up * c - side * s;
        Float3 worldOffset = rotatedSide * local.x + forward * local.y + rotatedUp * local.z;
        Float3 worldNormal = Normalize(rotatedSide * localNormal.x + forward * localNormal.y + rotatedUp * localNormal.z);
        float size = particle.Alive == 0u ? 0.0f : Max(0.0f, particle.Size);
        Float3 worldPosition = particle.Position + worldOffset * size;
        Float4 world = new Float4(worldPosition, 1.0f);
        Varyings output;
        output.Position = new Float4(Dot(world, View.X), Dot(world, View.Y), Dot(world, View.Z), Dot(world, View.W));
        output.WorldPosition = worldPosition;
        output.Normal = worldNormal;
        output.Color = particle.Color;
        output.Uv = vertex.Uv;
        return output;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 MeshPS(Varyings input)
    {
        Float3 normal = Normalize(input.Normal);
        Float3 sunDirection = Normalize(Lights.SunDirection.xyz);
        float metallic = Saturate(Lights.Material.x);
        float roughness = Clamp(Lights.Material.y, 0.04f, 1.0f);
        Float3 viewDirection = Normalize(View.Position.xyz - input.WorldPosition);
        Float3 halfVector = Normalize(sunDirection + viewDirection);
        float diffuse = Saturate(Dot(normal, sunDirection));
        float specularPower = 2.0f / (roughness * roughness) - 2.0f;
        float specular = Pow(Saturate(Dot(normal, halfVector)), Max(1.0f, specularPower));
        Float4 texel = Lights.TextureEnabled != 0u
            ? BaseColorTexture.Sample(LinearSampler, input.Uv)
            : new Float4(1.0f);
        Float3 baseColor = input.Color.xyz * Lights.BaseColor.xyz * texel.xyz;
        Float3 direct = Lights.SunColor.xyz * (diffuse * baseColor * (1.0f - metallic)
            + specular * Lerp(new Float3(0.04f), baseColor, metallic));
        Float3 illumination = Lights.Ambient.xyz * baseColor * (1.0f - metallic) + direct;
        illumination += PointContribution(input.WorldPosition, normal, baseColor, metallic, roughness,
            Lights.PointPositionRange0, Lights.PointColor0);
        illumination += PointContribution(input.WorldPosition, normal, baseColor, metallic, roughness,
            Lights.PointPositionRange1, Lights.PointColor1);
        illumination += PointContribution(input.WorldPosition, normal, baseColor, metallic, roughness,
            Lights.PointPositionRange2, Lights.PointColor2);
        illumination += PointContribution(input.WorldPosition, normal, baseColor, metallic, roughness,
            Lights.PointPositionRange3, Lights.PointColor3);
        Float3 emissive = Lights.Emissive.xyz;
        float alpha = Saturate(input.Color.w * Lights.BaseColor.w * texel.w);
        return new Float4((illumination + emissive) * alpha, alpha);
    }

    private static Float3 PointContribution(Float3 position, Float3 normal, Float3 baseColor,
        float metallic, float roughness, Float4 positionRange, Float4 color)
    {
        Float3 delta = positionRange.xyz - position;
        float distance = Length(delta);
        float attenuation = positionRange.w > 0.0f ? Saturate(1.0f - distance / positionRange.w) : 0.0f;
        Float3 lightDirection = distance > 1e-5f ? delta / distance : new Float3(0.0f, 1.0f, 0.0f);
        float diffuse = Saturate(Dot(normal, lightDirection));
        Float3 halfVector = Normalize(lightDirection + new Float3(0.0f, 0.0f, 1.0f));
        float specular = Pow(Saturate(Dot(normal, halfVector)), Max(1.0f, 2.0f / (roughness * roughness) - 2.0f));
        return color.xyz * attenuation * attenuation
            * (diffuse * baseColor * (1.0f - metallic) + specular * Lerp(new Float3(0.04f), baseColor, metallic));
    }
}
