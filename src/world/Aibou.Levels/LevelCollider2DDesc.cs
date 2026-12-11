using System.Numerics;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes a 2D physics collider attached to an entity in a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelCollider2DDesc
{
    /// <summary>
    /// Gets or sets the collider shape kind: <c>"box"</c>, <c>"circle"</c>, or <c>"capsule"</c>.
    /// </summary>
    public string Kind { get; set; } = "box";

    /// <summary>
    /// Gets or sets shape dimensions: half-extents <c>(X, Y)</c> for boxes, radius in <c>X</c> for circles,
    /// or radius in <c>X</c> and half-height in <c>Y</c> for capsules. Non-positive components fall back to defaults.
    /// </summary>
    public Vector2 Extents { get; set; }

    /// <summary>
    /// Gets or sets the body motion type: <c>"static"</c>, <c>"dynamic"</c>, or <c>"kinematic"</c>.
    /// </summary>
    public string Motion { get; set; } = "static";

    /// <summary>
    /// Gets or sets the physics collision layer index.
    /// </summary>
    public byte Layer { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the collider acts as a non-solid sensor trigger.
    /// </summary>
    public bool Sensor { get; set; }

    /// <summary>
    /// Gets or sets the surface friction coefficient.
    /// </summary>
    public float Friction { get; set; } = 0.5f;

    /// <summary>
    /// Gets or sets the surface restitution (bounciness) coefficient.
    /// </summary>
    public float Restitution { get; set; } = 0.1f;

    /// <summary>
    /// Gets or sets the shape density.
    /// </summary>
    public float Density { get; set; } = 1.0f;

    /// <summary>
    /// Gets or sets the per-body gravity multiplier.
    /// </summary>
    public float GravityScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets or sets a value indicating whether angular rotation is locked.
    /// </summary>
    public bool FixedRotation { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether continuous collision detection (bullet mode) is enabled.
    /// </summary>
    public bool Bullet { get; set; }
}
