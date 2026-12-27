using System.Numerics;

namespace Aibou.Vfx;

/// <summary>Creates deterministic per-particle mesh transforms into caller-owned storage.</summary>
public static class VfxMeshParticleLayout
{
    /// <summary>Builds transform/color/material data for the live prefix of a particle span.</summary>
    public static int Build(ReadOnlySpan<VfxParticle> particles, Span<VfxMeshParticleInstance> destination,
        float metallic = 0f, float roughness = 0.5f, bool alignToVelocity = true)
    {
        metallic = Math.Clamp(float.IsFinite(metallic) ? metallic : 0f, 0f, 1f);
        roughness = Math.Clamp(float.IsFinite(roughness) ? roughness : 0.5f, 0.04f, 1f);
        int written = Math.Min(particles.Length, destination.Length);
        for (int i = 0; i < written; i++)
        {
            VfxParticle particle = particles[i];
            Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, particle.Rotation);
            if (alignToVelocity && particle.Velocity.LengthSquared() > 1e-8f)
            {
                Vector3 forward = Vector3.Normalize(particle.Velocity);
                Vector3 up = MathF.Abs(Vector3.Dot(forward, Vector3.UnitY)) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
                rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(
                    Matrix4x4.CreateWorld(Vector3.Zero, forward, up))) * rotation;
            }
            float size = MathF.Max(0f, particle.Size);
            destination[i] = new VfxMeshParticleInstance
            {
                World = Matrix4x4.CreateScale(size) * Matrix4x4.CreateFromQuaternion(rotation)
                    * Matrix4x4.CreateTranslation(particle.Position),
                Color = particle.Color,
                Metallic = metallic,
                Roughness = roughness
            };
        }
        return written;
    }
}
