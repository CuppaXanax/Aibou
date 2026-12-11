using System.Numerics;
using Aibou.Core.Math;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes the local position, rotation, and scale of an entity within a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelTransformDesc
{
    /// <summary>
    /// Gets or sets the local position.
    /// </summary>
    public Vector3 Position { get; set; } = Vector3.Zero;

    /// <summary>
    /// Gets or sets the local rotation. The value is normalized by <see cref="ToTransform"/>; a zero quaternion is treated as <see cref="Quaternion.Identity"/>.
    /// </summary>
    public Quaternion Rotation { get; set; } = Quaternion.Identity;

    /// <summary>
    /// Gets or sets the local scale.
    /// </summary>
    public Vector3 Scale { get; set; } = Vector3.One;

    /// <summary>
    /// Converts this serializable transform description into an engine <see cref="Transform"/>.
    /// </summary>
    /// <returns>The equivalent engine <see cref="Transform"/>.</returns>
    public Transform ToTransform()
    {
        Quaternion rotation = Rotation.LengthSquared() > 1e-12f
            ? Quaternion.Normalize(Rotation)
            : Quaternion.Identity;

        return new Transform(Position, rotation, Scale);
    }
}
