using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Physics;

namespace Aibou.Samples.Shared;

/// <summary>
/// Cross-platform 3D rigid-body crate tower and cannonball simulation driven through <see cref="IPhysicsWorld3D"/>.
/// </summary>
public sealed class PhysicsTowerSimulation
{
    private readonly List<(PhysicsBodyHandle Body, Vector3 Scale, Vector3 Color)> _bodies = [];

    public bool Paused { get; set; }
    public int BodyCount => _bodies.Count;

    public void ResetTower(IPhysicsWorld3D physics)
    {
        for (int i = 0; i < _bodies.Count; i++)
        {
            physics.DestroyBody(_bodies[i].Body);
        }

        _bodies.Clear();

        var floor = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(18f, 0.5f, 18f)));
        _bodies.Add((floor, new Vector3(36f, 1f, 36f), new Vector3(0.20f, 0.25f, 0.34f)));

        for (int y = 0; y < 12; y++)
        {
            for (int z = 0; z < 4; z++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var pos = new Vector3((x - 1.5f) * 1.12f, 0.52f + y * 1.02f, (z - 1.5f) * 1.12f);
                    var crate = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.5f, 0.5f, 0.5f), restitution: 0.15f, friction: 0.6f));
                    float t = y / 11f;
                    var col = new Vector3(0.25f + 0.65f * t, 0.65f - 0.25f * t, 0.85f - 0.45f * t);
                    _bodies.Add((crate, Vector3.One, col));
                }
            }
        }
    }

    public void FireCannonball(IPhysicsWorld3D physics, int maxBodies)
    {
        if (_bodies.Count >= maxBodies)
        {
            return;
        }

        var startPos = new Vector3(0f, 5.5f, 16f);
        var ball = physics.CreateBody(RigidBody3DDesc.DynamicSphere(startPos, radius: 1.1f, restitution: 0.35f));
        physics.SetLinearVelocity(ball, new Vector3(0f, 1.5f, -32f));
        _bodies.Add((ball, new Vector3(2.2f), new Vector3(0.98f, 0.32f, 0.18f)));
    }

    public int StepAndWriteInstanceData(IPhysicsWorld3D physics, float fixedDeltaTime, Span<float> destination)
    {
        if (!Paused)
        {
            physics.Step(fixedDeltaTime);
        }

        int count = _bodies.Count;
        for (int i = 0; i < count; i++)
        {
            var (body, scale, col) = _bodies[i];
            Vector3 p = physics.GetPosition(body);
            Quaternion r = physics.GetRotation(body);
            Matrix4x4 m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
            int dst = i * 20;
            MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1))
                .CopyTo(destination.Slice(dst, 16));
            destination[dst + 16] = col.X;
            destination[dst + 17] = col.Y;
            destination[dst + 18] = col.Z;
            destination[dst + 19] = 1.0f;
        }

        return count;
    }
}
