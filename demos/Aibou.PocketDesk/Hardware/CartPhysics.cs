using System.Numerics;

namespace PocketDesk;

internal interface ICartPhysics : IDisposable
{
    void Step(float dt);
    Matrix4x4 Pose(int index);
    void Enable(int index, bool enabled);
}

internal sealed class CartPhysics : ICartPhysics
{
    private const float FixedStep = 1f / 120f;
    private const float Gravity = 9.81f * 6f;
    private const float Restitution = .18f;
    private const float SleepVelocity = .32f;
    private readonly Body[] _bodies;
    private float _elapsed;
    private bool _disposed;

    public CartPhysics(Vector3[] starts)
    {
        ArgumentNullException.ThrowIfNull(starts);
        _bodies = new Body[starts.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            float tilt = i % 2 == 0 ? .065f : -.065f;
            _bodies[i].StartPosition = starts[i];
            _bodies[i].StartRotation = Quaternion.CreateFromYawPitchRoll(tilt, tilt, -.5f * tilt);
            Enable(i, true);
        }
    }

    public void Step(float dt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(dt) || dt <= 0f)
        {
            return;
        }

        _elapsed += Math.Min(dt, .25f);
        while (_elapsed >= FixedStep)
        {
            Simulate(FixedStep);
            _elapsed -= FixedStep;
        }
    }

    private void Simulate(float dt)
    {
        foreach (ref Body body in _bodies.AsSpan())
        {
            if (!body.Enabled || body.Sleeping)
            {
                continue;
            }

            body.Velocity.Y -= Gravity * dt;
            body.Position += body.Velocity * dt;
            float support = VerticalExtent(body.Rotation);
            if (body.Position.Y < support)
            {
                body.Position.Y = support;
                if (body.Velocity.Y < 0f)
                {
                    body.Velocity.Y = -body.Velocity.Y * Restitution;
                    body.Velocity.X *= .76f;
                    body.Velocity.Z *= .76f;
                    if (body.Velocity.Y < SleepVelocity)
                    {
                        body.Velocity = Vector3.Zero;
                        body.Sleeping = true;
                    }
                }
            }
        }
    }

    private static float VerticalExtent(Quaternion rotation)
    {
        Matrix4x4 matrix = Matrix4x4.CreateFromQuaternion(rotation);
        return 2.85f * MathF.Abs(matrix.M12) +
            .325f * MathF.Abs(matrix.M22) +
            3.2f * MathF.Abs(matrix.M32);
    }

    public Matrix4x4 Pose(int index)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ref Body body = ref _bodies[index];
        Quaternion rotation = body.Enabled ? body.Rotation : body.StartRotation;
        Vector3 position = body.Enabled ? body.Position : body.StartPosition;
        Matrix4x4 pose = Matrix4x4.CreateFromQuaternion(rotation);
        pose.Translation = position;
        return pose;
    }

    public void Enable(int index, bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ref Body body = ref _bodies[index];
        if (body.Enabled == enabled)
        {
            return;
        }

        body.Enabled = enabled;
        body.Position = body.StartPosition;
        body.Rotation = body.StartRotation;
        body.Velocity = Vector3.Zero;
        body.Sleeping = false;
    }

    public void Dispose()
    {
        _disposed = true;
        Array.Clear(_bodies);
    }

    private struct Body
    {
        public Vector3 StartPosition;
        public Quaternion StartRotation;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public bool Enabled;
        public bool Sleeping;
    }
}
