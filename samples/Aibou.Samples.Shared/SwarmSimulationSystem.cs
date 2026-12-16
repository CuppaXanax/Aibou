using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.World;

namespace Aibou.Samples.Shared;

/// <summary>
/// Animates a 3D swarm of Structure-of-Arrays entities in <see cref="EntityWorld"/> across selectable Wave, Vortex, and Galaxy formations.
/// </summary>
public sealed class SwarmSimulationSystem : IWorldSystem
{
    public const int GridSide = 32;
    public const int EntityCount = GridSide * GridSide; // 1,024 live ECS entities

    private readonly EntityId[] _entities = new EntityId[EntityCount];
    private float _time;

    public TickPhase Phase => TickPhase.PrePhysics;
    public int Pattern { get; set; } // 0 = Wave, 1 = Vortex, 2 = Galaxy
    public bool Paused { get; set; }

    public ReadOnlySpan<EntityId> Entities => _entities;

    public void SpawnSwarm(EntityWorld world)
    {
        for (int i = 0; i < EntityCount; i++)
        {
            var actor = world.Spawn();
            _entities[i] = actor.Id;
        }
        UpdateTransforms(world);
    }

    public void Execute(EntityWorld world, float deltaTime)
    {
        if (!Paused)
        {
            _time += MathF.Min(deltaTime, 0.05f);
        }

        UpdateTransforms(world);
    }

    /// <summary>
    /// Packs world matrices and procedural RGBA colors for all swarm entities into a flat float buffer (20 floats per instance).
    /// </summary>
    public int WriteInstanceData(EntityWorld world, float elapsedSeconds, Span<float> destination)
    {
        world.Transforms.PropagateWorldMatrices();
        var transforms = world.Transforms;
        int count = _entities.Length;

        for (int i = 0; i < count; i++)
        {
            Matrix4x4 m = transforms.GetWorldMatrix(_entities[i].SlotIndex);
            int dst = i * 20;
            MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1))
                .CopyTo(destination.Slice(dst, 16));

            float h = ((float)(i % GridSide) / GridSide + elapsedSeconds * 0.06f) % 1.0f;
            float v = (float)(i / GridSide) / GridSide;
            destination[dst + 16] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 0.0f);
            destination[dst + 17] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 2.094f);
            destination[dst + 18] = 0.55f + 0.40f * MathF.Sin(v * 6.2831f + 4.188f);
            destination[dst + 19] = 1.0f;
        }

        return count;
    }

    private void UpdateTransforms(EntityWorld world)
    {
        var transforms = world.Transforms;
        float t = _time;
        int mode = Pattern;

        for (int i = 0; i < EntityCount; i++)
        {
            int gx = i % GridSide;
            int gz = i / GridSide;
            float nx = (gx - (GridSide - 1) * 0.5f) / (GridSide * 0.5f);
            float nz = (gz - (GridSide - 1) * 0.5f) / (GridSide * 0.5f);
            float r = MathF.Sqrt(nx * nx + nz * nz);
            float baseAngle = MathF.Atan2(nz, nx);

            Vector3 pos;
            Quaternion rot;
            Vector3 scale;

            if (mode == 0)
            {
                // Harmonic 3D Wave Field
                float y = MathF.Sin(nx * 4.5f + t * 2.2f) * MathF.Cos(nz * 4.5f - t * 1.7f) * 2.4f
                        + MathF.Sin(r * 7.0f - t * 3.0f) * 0.85f;
                pos = new Vector3(nx * 14f, y, nz * 14f);
                rot = Quaternion.CreateFromYawPitchRoll(t * 0.8f + nx * 1.5f, t * 0.6f + nz * 1.5f, 0f);
                float s = 0.28f + 0.14f * (0.5f + 0.5f * MathF.Sin(r * 6f - t * 3f));
                scale = new Vector3(s);
            }
            else if (mode == 1)
            {
                // Rising Spiral Vortex
                float twist = baseAngle + t * (1.8f - r * 0.9f) + r * 3.8f;
                float rad = 2.0f + r * 12.5f;
                float y = MathF.Sin(r * 5.0f - t * 2.5f) * 3.2f + (1.0f - r) * 2.8f - 1.4f;
                pos = new Vector3(MathF.Cos(twist) * rad, y, MathF.Sin(twist) * rad);
                rot = Quaternion.CreateFromYawPitchRoll(-twist, t * 1.2f + r * 2f, 0.4f);
                scale = new Vector3(0.24f + 0.20f * (1f - MathF.Min(1f, r)));
            }
            else
            {
                // 3-Arm Spiral Galaxy
                int arm = i % 3;
                float armOffset = arm * (MathF.PI * 2f / 3f);
                float u = (float)i / EntityCount;
                float rad = 1.2f + MathF.Pow(u, 0.7f) * 14.0f;
                float theta = armOffset + u * 9.5f + t * (0.9f / (0.25f + u));
                float y = MathF.Sin(theta * 2f + t) * (1.6f * (1f - u * 0.7f))
                        + MathF.Cos(i * 0.37f) * 0.6f;
                pos = new Vector3(MathF.Cos(theta) * rad, y, MathF.Sin(theta) * rad);
                rot = Quaternion.CreateFromYawPitchRoll(theta, t + u * 4f, u * 2f);
                scale = new Vector3(0.22f + 0.22f * (1f - u));
            }

            int slot = _entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = pos;
            transforms.GetRotationRef(slot) = rot;
            transforms.GetScaleRef(slot) = scale;
            transforms.MarkDirty(slot);
        }
    }
}
