using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Configures server-side anti-cheat and sanity validation bounds for client-authoritative co-op physics bodies (Model C).
/// </summary>
public sealed class AuthorityValidationOptions
{
    /// <summary>
    /// Gets or sets the maximum permitted linear speed in meters per second. Defaults to 30 m/s.
    /// </summary>
    public float MaxLinearSpeed { get; set; } = 30f;

    /// <summary>
    /// Gets or sets the maximum permitted angular speed in radians per second. Defaults to 32 rad/s.
    /// </summary>
    public float MaxAngularSpeed { get; set; } = 32f;

    /// <summary>
    /// Gets or sets the maximum permitted linear acceleration in meters per second squared. Defaults to 120 m/s².
    /// </summary>
    public float MaxLinearAcceleration { get; set; } = 120f;

    /// <summary>
    /// Gets or sets additional position slack in meters allowed beyond <c>MaxLinearSpeed * dt</c> before flagging a teleport violation. Defaults to 0.75 m.
    /// </summary>
    public float TeleportSlackMeters { get; set; } = 0.75f;

    /// <summary>
    /// Gets or sets the inclusive minimum world-space position bounds.
    /// </summary>
    public Vector3 WorldMin { get; set; } = new(-2048f, -512f, -2048f);

    /// <summary>
    /// Gets or sets the inclusive maximum world-space position bounds.
    /// </summary>
    public Vector3 WorldMax { get; set; } = new(2048f, 512f, 2048f);

    /// <summary>
    /// Gets or sets the number of ticks without a valid state update before authority automatically returns to the server. Defaults to 120 ticks.
    /// </summary>
    public uint InactivityTimeoutTicks { get; set; } = 120u;
}
