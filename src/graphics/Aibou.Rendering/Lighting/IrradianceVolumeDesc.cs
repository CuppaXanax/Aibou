using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Describes the world-space bounds and spacing of the probe-based global illumination irradiance volume.
/// </summary>
public struct IrradianceVolumeDesc
{
    /// <summary>
    /// Gets or sets the minimum world-space corner of the probe volume.
    /// </summary>
    public Vector3 Min;

    /// <summary>
    /// Gets or sets the maximum world-space corner of the probe volume.
    /// </summary>
    public Vector3 Max;

    /// <summary>
    /// Gets or sets the uniform world-space distance between adjacent probes.
    /// </summary>
    public float Spacing;

    /// <summary>
    /// Creates an <see cref="IrradianceVolumeDesc"/> initialized with default room-scale bounds.
    /// </summary>
    public static IrradianceVolumeDesc CreateDefault() => new()
    {
        Min = new Vector3(-8.0f, -0.5f, -8.0f),
        Max = new Vector3(8.0f, 7.5f, 8.0f),
        Spacing = 1.0f
    };
}
