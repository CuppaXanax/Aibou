using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

/// <summary>Represents a 3D local transform composed of position, quaternion rotation, and scale.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Transform
{
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The rotation.</summary>
    public Quaternion Rotation;
    /// <summary>The scale.</summary>
    public Vector3 Scale;

    /// <summary>Gets the identity.</summary>
    public static Transform Identity => new()
    {
        Position = Vector3.Zero,
        Rotation = Quaternion.Identity,
        Scale = Vector3.One
    };

    /// <summary>Initializes a new instance of <see cref="Transform"/>.</summary>
    public Transform(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }

    /// <summary>Converts this instance to matrix.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Matrix4x4 ToMatrix() =>
        Matrix4x4.CreateScale(Scale) *
        Matrix4x4.CreateFromQuaternion(Rotation) *
        Matrix4x4.CreateTranslation(Position);
}
