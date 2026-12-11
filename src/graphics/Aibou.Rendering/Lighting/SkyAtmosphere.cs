using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Configures the Preetham physical sky and image-based lighting atmosphere parameters for a <see cref="RenderScene"/>.
/// </summary>
public struct SkyAtmosphere
{
    /// <summary>
    /// Gets or sets atmospheric turbidity (typically between 1.8 and 10.0).
    /// </summary>
    public float Turbidity;

    /// <summary>
    /// Gets or sets the sky background radiance multiplier.
    /// </summary>
    public float SkyIntensity;

    /// <summary>
    /// Gets or sets the diffuse and specular image-based lighting intensity multiplier.
    /// </summary>
    public float IblIntensity;

    /// <summary>
    /// Gets or sets the linear RGB diffuse albedo of the lower-hemisphere ground bounce.
    /// </summary>
    public Vector3 GroundAlbedo;

    /// <summary>
    /// Creates a <see cref="SkyAtmosphere"/> instance initialized with default clear-day parameters.
    /// </summary>
    public static SkyAtmosphere CreateDefault() => new()
    {
        Turbidity = 2.5f,
        SkyIntensity = 1.0f,
        IblIntensity = 1.0f,
        GroundAlbedo = new Vector3(0.25f, 0.22f, 0.20f)
    };
}
