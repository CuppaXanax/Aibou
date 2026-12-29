using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Physics;

namespace PocketDesk;

internal sealed class JoltCartPhysics : ICartPhysics
{
    private const float Tick = 1f / 120f;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "The host owns the physics world.")]
    private readonly IPhysicsWorld3D _world;
    private readonly PhysicsBodyHandle _desk;
    private readonly PhysicsBodyHandle[] _bodies;
    private readonly RigidBody3DDesc[] _drops;
    private float _elapsed;
    private bool _disposed;

    public JoltCartPhysics(IAibouServiceProvider services, Vector3[] starts)
    {
        _world = services.GetRequiredService<IPhysicsWorld3D>();
        _bodies = new PhysicsBodyHandle[starts.Length];
        _drops = new RigidBody3DDesc[starts.Length];
        _desk = _world.CreateBody(RigidBody3DDesc.StaticBox(new(0, -1, 0), new(100, 1, 100)));
        try
        {
            for (int i = 0; i < starts.Length; i++)
            {
                float tilt = i % 2 == 0 ? .065f : -.065f;
                _drops[i] = RigidBody3DDesc.DynamicBox(starts[i], new(2.85f, .325f, 3.2f), .18f, .75f)
                    with
                {
                    Rotation = Quaternion.CreateFromYawPitchRoll(tilt, tilt, -.5f * tilt),
                    GravityFactor = 6f,
                    UseCcd = true
                };
                Enable(i, true);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Step(float dt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(dt) || dt <= 0)
        {
            return;
        }

        _elapsed += Math.Min(dt, .25f);
        while (_elapsed >= Tick)
        {
            _world.Step(Tick);
            _elapsed -= Tick;
        }
        _world.DrainContactEvents();
    }

    public Matrix4x4 Pose(int index)
    {
        PhysicsBodyHandle body = _bodies[index];
        var pose = Matrix4x4.CreateFromQuaternion(body.IsValid ? _world.GetRotation(body) : _drops[index].Rotation);
        pose.Translation = body.IsValid ? _world.GetPosition(body) : _drops[index].Position;
        return pose;
    }

    public void Enable(int index, bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ref PhysicsBodyHandle body = ref _bodies[index];
        if (enabled == body.IsValid)
        {
            return;
        }

        if (enabled)
        {
            body = _world.CreateBody(_drops[index]);
        }
        else
        {
            _world.DestroyBody(body);
            body = PhysicsBodyHandle.Invalid;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        for (int i = 0; i < _bodies.Length; i++)
        {
            Enable(i, false);
        }

        _world.DestroyBody(_desk);
        _disposed = true;
    }
}
