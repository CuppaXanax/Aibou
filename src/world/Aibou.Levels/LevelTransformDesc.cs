using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Levels;

/// <summary>
/// Describes the local position, rotation, and scale of an entity within a <see cref="LevelDocument"/>.
/// </summary>
public sealed class LevelTransformDesc
{
    /// <summary>
    /// Gets or sets the local position as three components <c>[x, y, z]</c>.
    /// </summary>
    public float[]? Position { get; set; }

    /// <summary>
    /// Gets or sets the local rotation as either Euler angles in degrees <c>[pitch, yaw, roll]</c> (3 elements)
    /// or a unit quaternion <c>[x, y, z, w]</c> (4 elements).
    /// </summary>
    public float[]? Rotation { get; set; }

    /// <summary>
    /// Gets or sets the local scale as three components <c>[x, y, z]</c>.
    /// </summary>
    public float[]? Scale { get; set; }

    /// <summary>
    /// Converts this serializable transform description into an engine <see cref="Transform"/>.
    /// </summary>
    public Transform ToTransform()
    {
        Vector3 position = Position is { Length: >= 3 }
            ? new Vector3(Position[0], Position[1], Position[2])
            : Vector3.Zero;

        Quaternion rotation = Quaternion.Identity;
        if (Rotation is { Length: >= 4 })
        {
            rotation = Quaternion.Normalize(new Quaternion(Rotation[0], Rotation[1], Rotation[2], Rotation[3]));
        }
        else if (Rotation is { Length: 3 })
        {
            const float degToRad = MathF.PI / 180f;
            rotation = Quaternion.CreateFromYawPitchRoll(
                Rotation[1] * degToRad,
                Rotation[0] * degToRad,
                Rotation[2] * degToRad);
        }

        Vector3 scale = Scale is { Length: >= 3 }
            ? new Vector3(Scale[0], Scale[1], Scale[2])
            : Vector3.One;

        return new Transform(position, rotation, scale);
    }
}
