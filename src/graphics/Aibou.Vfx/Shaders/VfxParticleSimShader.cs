using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Pure-C# GPU compute shader integrating particle kinematics, drag, turbulence, lifetime,
/// and optional ground-plane collision bounce in parallel.
/// </summary>
[AibouShader("AibouVfxParticleSim", LogicalPath = "Vfx/ParticleSim", Targets = ShaderTargets.All)]
internal static partial class VfxParticleSimShader
{
    /// <summary>GPU particle buffer element (64 bytes, mirrors <see cref="VfxParticle"/>).</summary>
    internal struct GpuParticle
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

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static GpuParticleSimConstants Constants;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuRwStructuredBuffer<GpuParticle> ParticlesUav;

    /// <summary>
    /// Compute shader entry point advancing one particle per thread.
    /// </summary>
    /// <param name="dtid">Global compute dispatch thread identifier.</param>
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void VfxParticleSimCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint idx = dtid.x;
        if (idx >= Constants.ParticleCount)
        {
            return;
        }

        GpuParticle p = ParticlesUav[idx];
        if (p.Alive == 0u)
        {
            return;
        }

        float dt = Constants.GravityAndDeltaTime.w;
        p.Age = p.Age + dt;
        if (p.Age >= p.Lifetime)
        {
            p.Alive = 0u;
            ParticlesUav[idx] = p;
            return;
        }

        Float3 vel = p.Velocity + Constants.GravityAndDeltaTime.xyz * dt;

        float turbulence = Constants.TurbulenceAndPad.x;
        if (turbulence > 0.0f)
        {
            float time = Constants.DragFloorBounceAndTime.w;
            float px = p.Position.x * 1.7f + time;
            float py = p.Position.y * 1.7f + time * 1.13f;
            float pz = p.Position.z * 1.7f + time * 0.87f;
            Float3 curl = new Float3(
                Sin(py) * Cos(pz) - Cos(py) * Sin(pz),
                Sin(pz) * Cos(px) - Cos(pz) * Sin(px),
                Sin(px) * Cos(py) - Cos(px) * Sin(py));
            vel = vel + curl * (turbulence * dt);
        }

        float drag = Max(0.0f, Constants.DragFloorBounceAndTime.x);
        if (drag > 0.0f)
        {
            float damping = Max(0.0f, 1.0f - drag * dt);
            vel = vel * damping;
        }

        Float3 pos = p.Position + vel * dt;
        p.Rotation = p.Rotation + p.AngularVelocity * dt;

        if (Constants.EnableFloorCollision != 0u)
        {
            float floorY = Constants.DragFloorBounceAndTime.y;
            if (pos.y < floorY)
            {
                pos = new Float3(pos.x, floorY, pos.z);
                if (vel.y < 0.0f)
                {
                    float restitution = Clamp(Constants.DragFloorBounceAndTime.z, 0.0f, 1.0f);
                    vel = new Float3(vel.x, -vel.y * restitution, vel.z);
                }
            }
        }

        p.Position = pos;
        p.Velocity = vel;
        ParticlesUav[idx] = p;
    }
}
