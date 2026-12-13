using System.Numerics;

namespace Aibou.Surfaces;

/// <summary>
/// Describes the position, orientation, and physical dimensions of a world-space planar surface quad.
/// </summary>
/// <param name="Position">Center of the surface quad in world space (meters).</param>
/// <param name="Rotation">Orientation of the surface quad; local +X is right, +Y is up, and +Z is the front normal.</param>
/// <param name="PhysicalSizeMeters">Physical width and height of the quad in meters.</param>
public readonly record struct SurfaceTransform3D(
    Vector3 Position,
    Quaternion Rotation,
    Vector2 PhysicalSizeMeters);
