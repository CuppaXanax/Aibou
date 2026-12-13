using System.Numerics;

namespace Aibou.Core.Math;

/// <summary>
/// Receives notifications when <see cref="WorldOriginController"/> recenters the local floating origin.
/// </summary>
public interface IWorldOriginShiftListener
{
    /// <summary>
    /// Invoked after the floating origin shifts, providing the delta to add to local-space positions and the updated global <see cref="WorldOrigin"/>.
    /// </summary>
    /// <param name="localShiftDelta">The translation delta to add to local-space coordinates (typically the negated focal offset).</param>
    /// <param name="newOrigin">The updated double-precision global world origin.</param>
    void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin);
}
