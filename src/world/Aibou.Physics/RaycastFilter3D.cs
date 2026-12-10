namespace Aibou.Physics;

/// <summary>
/// Configures collision-layer masking, body exclusions, and sensor inclusion for a 3D physics raycast.
/// </summary>
public readonly struct RaycastFilter3D
{
    /// <summary>
    /// Bitmask of collision layers (bits 0–15) eligible to be hit by the ray.
    /// </summary>
    public uint LayerMask { get; init; }

    /// <summary>
    /// Optional first physics body handle excluded from raycast hits.
    /// </summary>
    public PhysicsBodyHandle Ignore0 { get; init; }

    /// <summary>
    /// Optional second physics body handle excluded from raycast hits.
    /// </summary>
    public PhysicsBodyHandle Ignore1 { get; init; }

    /// <summary>
    /// Indicates whether sensor (trigger) bodies can be hit by the ray.
    /// </summary>
    public bool IncludeSensors { get; init; }

    /// <summary>
    /// Gets the default raycast filter matching all layers, ignoring no bodies, and excluding sensors.
    /// </summary>
    public static RaycastFilter3D Default => new()
    {
        LayerMask = uint.MaxValue,
        Ignore0 = PhysicsBodyHandle.Invalid,
        Ignore1 = PhysicsBodyHandle.Invalid,
        IncludeSensors = false
    };

    /// <summary>
    /// Initializes a new <see cref="RaycastFilter3D"/> with the specified filtering options.
    /// </summary>
    public RaycastFilter3D(
        uint layerMask = uint.MaxValue,
        PhysicsBodyHandle ignore0 = default,
        PhysicsBodyHandle ignore1 = default,
        bool includeSensors = false)
    {
        LayerMask = layerMask;
        Ignore0 = ignore0;
        Ignore1 = ignore1;
        IncludeSensors = includeSensors;
    }
}
