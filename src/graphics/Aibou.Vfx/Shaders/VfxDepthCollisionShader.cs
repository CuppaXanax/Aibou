using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

[AibouShader("AibouVfxSceneDepthCollision")]
internal static partial class VfxDepthCollisionShader
{
    internal struct Particle
    {
        public Float3 Position;
        public float Age;
        public Float3 Velocity;
        public float Lifetime;
        public Float4 Color;
        public float Size;
        public float Rotation;
        public float AngularVelocity;
        public uint Alive;
    }

    internal struct Constants
    {
        public Float4 ViewX, ViewY, ViewZ, ViewW;
        public Float4 CameraPositionThickness;
        public Float4 CameraForwardRestitution;
        public Float4 FrictionAndPad;
        public UInt4 DimensionsCount;
    }

    [ConstantBuffer, ShaderBinding(0, 0)]
    internal static Constants Frame;
    [ShaderBinding(0, 1)]
    internal static GpuRwStructuredBuffer<Particle> Particles;
    [ShaderBinding(1, 0)]
    internal static GpuTexture2D<Float4> NormalDepth;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    internal static void ResolveCS([SvDispatchThreadId] UInt3 dispatchId)
    {
        uint index = dispatchId.x;
        if (index >= Frame.DimensionsCount.z)
        {
            return;
        }

        Particle particle = Particles[index];
        if (particle.Alive == 0u)
        {
            return;
        }

        Float4 world = new Float4(particle.Position, 1.0f);
        Float4 clip = new Float4(Dot(world, Frame.ViewX), Dot(world, Frame.ViewY),
            Dot(world, Frame.ViewZ), Dot(world, Frame.ViewW));
        if (clip.w <= 1e-5f)
        {
            return;
        }

        Float2 uv = new Float2(clip.x / clip.w * 0.5f + 0.5f, 0.5f - clip.y / clip.w * 0.5f);
        if (uv.x < 0.0f || uv.y < 0.0f || uv.x >= 1.0f || uv.y >= 1.0f)
        {
            return;
        }

        Int3 pixel = new Int3((int)(uv.x * (float)Frame.DimensionsCount.x),
            (int)(uv.y * (float)Frame.DimensionsCount.y), 0);
        Float4 surface = NormalDepth.Load(pixel);
        float surfaceDepth = surface.w;
        if (surfaceDepth <= 0.0f)
        {
            return;
        }

        float particleDepth = Dot(particle.Position - Frame.CameraPositionThickness.xyz,
            Frame.CameraForwardRestitution.xyz);
        float penetration = particleDepth + Frame.CameraPositionThickness.w - surfaceDepth;
        if (penetration <= 0.0f)
        {
            return;
        }

        Float3 normal = Normalize(surface.xyz);
        float normalVelocity = Dot(particle.Velocity, normal);
        float alignment = Max(0.1f, Abs(Dot(normal, Frame.CameraForwardRestitution.xyz)));
        particle.Position = particle.Position + normal * (penetration / alignment);
        if (normalVelocity < 0.0f)
        {
            Float3 normalPart = normal * normalVelocity;
            Float3 tangentPart = particle.Velocity - normalPart;
            float friction = Saturate(Frame.FrictionAndPad.x);
            float restitution = Saturate(Frame.CameraForwardRestitution.w);
            particle.Velocity = tangentPart * (1.0f - friction) - normalPart * restitution;
        }
        Particles[index] = particle;
    }
}
