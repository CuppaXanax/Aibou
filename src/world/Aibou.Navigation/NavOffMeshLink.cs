using System.Numerics;

namespace Aibou.Navigation;

/// <summary>
/// Describes an off-mesh traversal link connecting two walkable regions (such as a jump, drop-down, ladder, or teleporter).
/// </summary>
/// <param name="Start">World-space start point of the link.</param>
/// <param name="End">World-space destination point of the link.</param>
/// <param name="Radius">Snap radius around the endpoints, in meters.</param>
/// <param name="Bidirectional">When <see langword="true"/>, agents may traverse from End back to Start as well as Start to End.</param>
/// <param name="AreaId">Navigation area identifier assigned to the link (0–63).</param>
/// <param name="Flags">Bitmask of traversal capability flags required to use this link.</param>
/// <param name="UserId">Optional game-defined identifier returned to gameplay systems during traversal.</param>
public readonly record struct NavOffMeshLink(
    Vector3 Start,
    Vector3 End,
    float Radius = 0.6f,
    bool Bidirectional = true,
    byte AreaId = 0,
    ushort Flags = 1,
    int UserId = 0);
