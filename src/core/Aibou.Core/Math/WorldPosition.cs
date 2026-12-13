using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Represents a double-precision global world-space position for large-world coordinate systems.
/// </summary>
/// <param name="X">The global X coordinate in meters.</param>
/// <param name="Y">The global Y coordinate in meters.</param>
/// <param name="Z">The global Z coordinate in meters.</param>
public readonly record struct WorldPosition(double X, double Y, double Z)
{
    /// <summary>Gets the global origin position <c>(0, 0, 0)</c>.</summary>
    public static WorldPosition Zero => default;

    /// <summary>
    /// Converts a single-precision position relative to <paramref name="origin"/> into a double-precision <see cref="WorldPosition"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldPosition FromLocal(Vector3 localPosition, in WorldOrigin origin) =>
        new(origin.X + localPosition.X, origin.Y + localPosition.Y, origin.Z + localPosition.Z);

    /// <summary>
    /// Converts this double-precision global position into a single-precision local position relative to <paramref name="origin"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector3 ToLocal(in WorldOrigin origin) =>
        new((float)(X - origin.X), (float)(Y - origin.Y), (float)(Z - origin.Z));

    /// <summary>
    /// Computes the squared Euclidean distance between two global world positions.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double DistanceSquared(in WorldPosition left, in WorldPosition right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        double dz = left.Z - right.Z;
        return (dx * dx) + (dy * dy) + (dz * dz);
    }

    /// <summary>
    /// Computes the Euclidean distance between two global world positions.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Distance(in WorldPosition left, in WorldPosition right) =>
        System.Math.Sqrt(DistanceSquared(in left, in right));

    /// <summary>Adds a local single-precision offset to a global position.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldPosition operator +(WorldPosition left, Vector3 offset) =>
        new(left.X + offset.X, left.Y + offset.Y, left.Z + offset.Z);

    /// <summary>Adds two global positions component-wise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldPosition operator +(WorldPosition left, WorldPosition right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);

    /// <summary>Subtracts a local single-precision offset from a global position.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldPosition operator -(WorldPosition left, Vector3 offset) =>
        new(left.X - offset.X, left.Y - offset.Y, left.Z - offset.Z);

    /// <summary>Subtracts two global positions component-wise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldPosition operator -(WorldPosition left, WorldPosition right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
}
