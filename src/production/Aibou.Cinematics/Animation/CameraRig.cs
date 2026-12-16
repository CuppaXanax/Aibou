using System.Numerics;

namespace Aibou.Cinematics.Animation;

/// <summary>Deterministic camera rig configuration, independent of any renderer or global preview state.</summary>
public readonly struct CameraRig
{
    private readonly Vector3 _from;
    private readonly Vector3 _to;
    private readonly Quaternion _rotation;
    private readonly float _a;
    private readonly float _b;
    private readonly float _c;
    private readonly CameraLens _lens;

    private CameraRig(CameraRigKind kind, Vector3 from, Vector3 to, Quaternion rotation, float a, float b, float c, CameraLens lens)
    {
        Kind = kind;
        _from = from;
        _to = to;
        _rotation = rotation;
        _a = a;
        _b = b;
        _c = c;
        _lens = lens;
    }
    /// <summary>Gets the rig kind.</summary>
    public CameraRigKind Kind { get; }
    internal Vector3 SerializedFrom => _from;
    internal Vector3 SerializedTo => _to;
    internal Quaternion SerializedRotation => _rotation;
    internal float SerializedA => _a;
    internal float SerializedB => _b;
    internal float SerializedC => _c;
    internal CameraLens SerializedLens => _lens;

    internal static CameraRig FromSerialized(CameraRigKind kind, Vector3 from, Vector3 to, Quaternion rotation,
        float a, float b, float c, CameraLens lens)
    {
        var rig = new CameraRig(kind, from, to, rotation, a, b, c, lens);
        _ = rig.Evaluate(0f).Normalize();
        return rig;
    }

    /// <summary>Creates a static camera.</summary>
    public static CameraRig Static(CameraPose pose)
    {
        pose = pose.Normalize();
        return new(CameraRigKind.Static, pose.Position, default, pose.Rotation, 0f, 0f, 0f, pose.Lens);
    }

    /// <summary>Creates a deterministic look-at camera.</summary>
    public static CameraRig LookAt(Vector3 position, Vector3 target, float verticalFieldOfView = 50f)
    {
        CameraLens lens = CameraLens.FromVerticalFieldOfView(verticalFieldOfView);
        return LookAt(position, target, lens);
    }

    /// <summary>Creates a deterministic look-at camera with explicit filmback and lens settings.</summary>
    public static CameraRig LookAt(Vector3 position, Vector3 target, CameraLens lens)
    {
        lens.Validate();
        if (!IsFinite(position) || !IsFinite(target) || Vector3.DistanceSquared(position, target) < 1e-12f)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Camera position and target must be finite and distinct.");
        }

        Vector3 forward = Vector3.Normalize(target - position);
        var rotation = CreateLookRotation(position, forward);
        return new(CameraRigKind.LookAt, position, target, Quaternion.Normalize(rotation), 0f, 0f, 0f, lens);
    }

    /// <summary>Creates an orbit camera around a target; angles are radians and elevation is clamped away from the poles.</summary>
    public static CameraRig Orbit(Vector3 target, float radius, float azimuth, float elevation, float verticalFieldOfView = 50f)
    {
        CameraLens lens = CameraLens.FromVerticalFieldOfView(verticalFieldOfView);
        return Orbit(target, radius, azimuth, elevation, lens);
    }

    /// <summary>Creates an orbit camera with explicit filmback and lens settings.</summary>
    public static CameraRig Orbit(Vector3 target, float radius, float azimuth, float elevation, CameraLens lens)
    {
        lens.Validate();
        if (!IsFinite(target) || !float.IsFinite(radius) || radius <= 0f ||
            !float.IsFinite(azimuth) || !float.IsFinite(elevation))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), "Orbit parameters must be finite and radius positive.");
        }

        return new(CameraRigKind.Orbit, target, default, Quaternion.Identity, radius, azimuth,
            Math.Clamp(elevation, -MathF.PI / 2f + 1e-4f, MathF.PI / 2f - 1e-4f), lens);
    }

    /// <summary>Creates a fixed-duration linear dolly between two camera positions with a fixed rotation.</summary>
    public static CameraRig Dolly(Vector3 start, Vector3 end, Quaternion rotation, float verticalFieldOfView = 50f)
    {
        CameraLens lens = CameraLens.FromVerticalFieldOfView(verticalFieldOfView);
        return Dolly(start, end, rotation, lens);
    }

    /// <summary>Creates a linear dolly with explicit filmback and lens settings.</summary>
    public static CameraRig Dolly(Vector3 start, Vector3 end, Quaternion rotation, CameraLens lens)
    {
        lens.Validate();
        if (!IsFinite(start) || !IsFinite(end) || !IsFinite(rotation) || rotation.LengthSquared() < 1e-12f)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "Dolly endpoints and rotation must be finite and rotation non-zero.");
        }

        return new(CameraRigKind.Dolly, start, end, Quaternion.Normalize(rotation), 0f, 0f, 0f, lens);
    }

    /// <summary>Evaluates this rig with normalized shot progress in [0, 1].</summary>
    public CameraPose Evaluate(float progress)
    {
        if (!float.IsFinite(progress))
        {
            throw new ArgumentOutOfRangeException(nameof(progress));
        }

        float t = Math.Clamp(progress, 0f, 1f);
        return Kind switch
        {
            CameraRigKind.Static => new(_from, _rotation, _lens),
            CameraRigKind.LookAt => new(_from, _rotation, _lens),
            CameraRigKind.Orbit => EvaluateOrbit(),
            CameraRigKind.Dolly => new(Vector3.Lerp(_from, _to, t), _rotation, _lens),
            _ => throw new InvalidOperationException("The camera rig is uninitialized.")
        };
    }

    private CameraPose EvaluateOrbit()
    {
        float horizontal = _a * MathF.Cos(_c);
        var position = _from + new Vector3(horizontal * MathF.Sin(_b), _a * MathF.Sin(_c), horizontal * MathF.Cos(_b));
        Vector3 forward = Vector3.Normalize(_from - position);
        Quaternion rotation = CreateLookRotation(position, forward);
        return new(position, rotation, _lens);
    }

    private static Quaternion CreateLookRotation(Vector3 position, Vector3 forward)
    {
        Vector3 up = MathF.Abs(Vector3.Dot(forward, Vector3.UnitY)) > 0.999f ? Vector3.UnitZ : Vector3.UnitY;
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(position, forward, up)));
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    private static bool IsFinite(Quaternion value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}

