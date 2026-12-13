using System.Numerics;

namespace Aibou.World.Components;

/// <summary>
/// Stores a render-only position and rotation offset applied during <see cref="TickPhase.RenderSync"/> without mutating simulation <see cref="TransformStorage"/>.
/// Used for smooth visual error decay after network reconciliation or physics state synchronization.
/// </summary>
public struct RenderPoseOffset : IEquatable<RenderPoseOffset>
{
    /// <summary>The world-space visual position offset added to the rendered matrix.</summary>
    public Vector3 PositionOffset;

    /// <summary>The visual rotation offset applied to the rendered matrix.</summary>
    public Quaternion RotationOffset;

    /// <summary>
    /// Initializes a new instance of the <see cref="RenderPoseOffset"/> struct.
    /// </summary>
    /// <param name="positionOffset">The visual position offset.</param>
    /// <param name="rotationOffset">The visual rotation offset.</param>
    public RenderPoseOffset(Vector3 positionOffset, Quaternion rotationOffset)
    {
        PositionOffset = positionOffset;
        RotationOffset = rotationOffset;
    }

    /// <summary>
    /// Gets an identity <see cref="RenderPoseOffset"/> with zero position offset and identity rotation.
    /// </summary>
    public static RenderPoseOffset Identity => new(Vector3.Zero, Quaternion.Identity);

    /// <inheritdoc />
    public readonly bool Equals(RenderPoseOffset other) =>
        PositionOffset.Equals(other.PositionOffset) && RotationOffset.Equals(other.RotationOffset);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is RenderPoseOffset other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(PositionOffset, RotationOffset);

    /// <summary>Determines whether two <see cref="RenderPoseOffset"/> values are equal.</summary>
    public static bool operator ==(RenderPoseOffset left, RenderPoseOffset right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="RenderPoseOffset"/> values are not equal.</summary>
    public static bool operator !=(RenderPoseOffset left, RenderPoseOffset right) => !left.Equals(right);
}
