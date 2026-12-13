using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Core.Math;

/// <summary>
/// Represents the double-precision global anchor of the current single-precision local simulation space.
/// </summary>
/// <param name="X">The global X coordinate of the local origin in meters.</param>
/// <param name="Y">The global Y coordinate of the local origin in meters.</param>
/// <param name="Z">The global Z coordinate of the local origin in meters.</param>
public readonly record struct WorldOrigin(double X, double Y, double Z)
{
    /// <summary>Gets the unshifted global origin <c>(0, 0, 0)</c>.</summary>
    public static WorldOrigin Zero => default;

    /// <summary>
    /// Returns a new <see cref="WorldOrigin"/> advanced by <paramref name="localDelta"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public WorldOrigin Shift(Vector3 localDelta) =>
        new(X + localDelta.X, Y + localDelta.Y, Z + localDelta.Z);
}
