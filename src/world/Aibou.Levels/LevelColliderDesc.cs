using System.Numerics;
using MemoryPack;

namespace Aibou.Levels;

/// <summary>
/// Describes a 3D physics collider attached to an entity in a <see cref="LevelDocument"/>.
/// </summary>
[MemoryPackable]
public sealed partial class LevelColliderDesc
{
    /// <summary>
    /// Gets or sets the collider shape kind: <c>"box"</c>, <c>"sphere"</c>, <c>"capsule"</c>, or <c>"mesh"</c>.
    /// </summary>
    public string Kind { get; set; } = "box";

    /// <summary>
    /// Gets or sets shape dimensions: half-extents <c>(X, Y, Z)</c> for boxes, radius in <c>X</c> for spheres,
    /// or radius in <c>X</c> and half-height in <c>Y</c> for capsules. Non-positive components fall back to the shape's default dimensions.
    /// </summary>
    public Vector3 Extents { get; set; }

    /// <summary>
    /// Gets or sets the body motion type: <c>"static"</c>, <c>"dynamic"</c>, or <c>"kinematic"</c>.
    /// </summary>
    public string Motion { get; set; } = "static";

    /// <summary>
    /// Gets or sets the physics collision layer index in the range <c>[0, 15]</c>.
    /// </summary>
    public byte Layer { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the collider acts as a non-solid sensor trigger.
    /// </summary>
    public bool Sensor { get; set; }

    /// <summary>
    /// Gets or sets the optional URI of a model asset supplying triangle-mesh collider geometry.
    /// When omitted on a <c>"mesh"</c> collider, the entity's own <see cref="LevelEntityDesc.Model"/> geometry is used.
    /// </summary>
    public string? Mesh { get; set; }

    /// <summary>
    /// Gets or sets the surface friction coefficient.
    /// </summary>
    public float Friction { get; set; } = 0.5f;

    /// <summary>
    /// Gets or sets the surface restitution (bounciness) coefficient.
    /// </summary>
    public float Restitution { get; set; } = 0.1f;

    /// <summary>
    /// Gets or sets the body mass override in kilograms. A value of <c>0</c> uses the shape's default mass.
    /// </summary>
    public float Mass { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether continuous collision detection is enabled for dynamic bodies.
    /// </summary>
    public bool UseCcd { get; set; }
}
