using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

/// <summary>
/// Represents a two-dimensional local transform consisting of position, rotation in radians, scale, and sorting depth.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct Transform2D
{
    public Vector2 Position;
    public float Rotation;
    public Vector2 Scale;
    public float Depth;

    public static Transform2D Identity => new()
    {
        Position = Vector2.Zero,
        Rotation = 0f,
        Scale = Vector2.One,
        Depth = 0f
    };

    public Transform2D(Vector2 position, float rotation = 0f, Vector2? scale = null, float depth = 0f)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale ?? Vector2.One;
        Depth = depth;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Matrix3x2 ToMatrix() =>
        Matrix3x2.CreateScale(Scale) *
        Matrix3x2.CreateRotation(Rotation) *
        Matrix3x2.CreateTranslation(Position);
}
