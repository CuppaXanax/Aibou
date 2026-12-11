using System.Numerics;
using Aibou.Core.Math;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes the local two-dimensional position, rotation in radians, scale, and sorting depth of an entity within a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelTransform2DDesc
{
    /// <summary>
    /// Gets or sets the local 2D position.
    /// </summary>
    public Vector2 Position { get; set; } = Vector2.Zero;

    /// <summary>
    /// Gets or sets the local rotation in radians.
    /// </summary>
    public float Rotation { get; set; }

    /// <summary>
    /// Gets or sets the local 2D scale.
    /// </summary>
    public Vector2 Scale { get; set; } = Vector2.One;

    /// <summary>
    /// Gets or sets the sorting depth.
    /// </summary>
    public float Depth { get; set; }

    /// <summary>
    /// Converts this serializable transform description into an engine <see cref="Transform2D"/>.
    /// </summary>
    /// <returns>The equivalent engine <see cref="Transform2D"/>.</returns>
    public Transform2D ToTransform2D() => new(Position, Rotation, Scale, Depth);
}
